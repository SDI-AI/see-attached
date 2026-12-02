using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ReportCreator.Model;

namespace ReportCreator.Compile;

public sealed partial class HttpDataSourceProvider : IDataSourceProvider
{
    public DataSourceKind Kind => DataSourceKind.Http;

    public Task<DataSourcePage> ReadAsync(DataSourceRead read, CancellationToken cancellationToken) =>
        SendAsync(read, parse: true, cancellationToken);

    public async Task<string> TestAsync(DataSource source, DataSourceSettings settings, CancellationToken cancellationToken)
    {
        if (DataSourceRules.UrlParameters(source.Url).Count > 0)
            return "This URL needs parameter values. Use Preview.";
        if (DataSourceRules.LooksLikeCredential(source.Connection))
            return "The report cannot hold a connection string.";

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in source.Headers ?? [])
        {
            if (!DataSourceRules.IsHeaderName(header.Name) || !ParameterRules.IsName(header.Secret))
                return "A header must name a secret.";
            var value = settings.ResolveSecret(header.Secret);
            if (string.IsNullOrEmpty(value))
                return $"Secret '{header.Secret}' is not configured.";
            headers[header.Name] = value;
        }

        var read = new DataSourceRead
        {
            Source = source,
            Settings = settings,
            Parameters = new Dictionary<string, BoundParameter>(),
            Secret = string.IsNullOrWhiteSpace(source.Connection) ? "" : settings.ResolveSecret(source.Connection) ?? "",
            Headers = headers
        };
        var page = await SendAsync(read, parse: false, cancellationToken);
        return page.Failure is null ? "The request returned 200." : FirstUpper(page.Failure);
    }

    private async Task<DataSourcePage> SendAsync(DataSourceRead read, bool parse, CancellationToken cancellationToken)
    {
        if (!TryBuildUri(read, out var uri, out var problem))
            return Fail(problem);

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return Fail("the URL cannot include a password");
        if (!DataSourceSettings.HostAllowed(uri, read.Settings.AllowedHosts))
            return Fail("the host is not allowed");

        var ownsHandler = read.Settings.HttpHandler is null;
        var handler = read.Settings.HttpHandler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false };
        using var client = new HttpClient(handler, disposeHandler: ownsHandler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        foreach (var header in read.Headers)
        {
            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value))
                return Fail("a header was rejected");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(read.Settings.WebTimeout);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if ((int)response.StatusCode is >= 300 and < 400)
                return Fail("the request was redirected");
            if (!response.IsSuccessStatusCode)
                return Fail("the request returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
            if (!parse)
                return new DataSourcePage { Value = new JsonObject() };

            if (response.Content.Headers.ContentLength is long advertised && advertised > read.Settings.ByteCap)
                return Fail("the response is larger than the limit");

            var bytes = await ReadLimited(response.Content, read.Settings.ByteCap, timeout.Token);
            if (bytes is null)
                return Fail("the response is larger than the limit");

            JsonNode? node;
            try
            {
                node = JsonNode.Parse(bytes);
            }
            catch (JsonException)
            {
                return Fail("the response was not JSON");
            }

            if (!TrySelect(node, read.Source.JsonPath, out var selected) || selected is null)
            {
                var path = string.IsNullOrWhiteSpace(read.Source.JsonPath) ? "$" : read.Source.JsonPath.Trim();
                return Fail($"the response has no value at '{path}'");
            }

            if (selected is not (JsonObject or JsonArray))
                return Fail("the response has no rows");

            var copy = JsonNode.Parse(selected.ToJsonString());
            return new DataSourcePage { Value = copy };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail("the request timed out");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException)
        {
            return Fail("the request failed");
        }
        catch (Exception exception)
        {
            return Fail(DataSourceSafety.IsTimeout(exception) ? "the request timed out" : "the request failed");
        }
    }

    private static bool TryBuildUri(DataSourceRead read, out Uri uri, out string problem)
    {
        uri = null!;
        problem = "";
        var template = read.Source.Url?.Trim() ?? "";
        if (template.Length == 0 || template.Length > DataSourceRules.MaxUrlLength)
        {
            problem = "the URL is not absolute";
            return false;
        }

        var applied = Apply(template, read.Parameters);
        if (applied.Contains('{') || applied.Contains('}'))
        {
            problem = "the URL has an unknown placeholder";
            return false;
        }

        if (!applied.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(read.Secret, UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https"))
            {
                problem = "the base URL is not configured";
                return false;
            }

            if (!Uri.TryCreate(root, applied, out var relative))
            {
                problem = "the URL is not absolute";
                return false;
            }

            uri = relative;
            return true;
        }

        if (!Uri.TryCreate(applied, UriKind.Absolute, out var absolute) || absolute.Scheme is not ("http" or "https"))
        {
            problem = "the URL must be http or https";
            return false;
        }

        uri = absolute;
        return true;
    }

    internal static string Apply(string template, IReadOnlyDictionary<string, BoundParameter> parameters) =>
        UrlToken().Replace(template, match =>
        {
            var name = match.Groups["name"].Value;
            if (!parameters.TryGetValue(name, out var parameter))
                return match.Value;
            return Uri.EscapeDataString(Text(parameter));
        });

    private static string Text(BoundParameter parameter) => parameter.Value switch
    {
        null => "",
        DateTime date => date.TimeOfDay == TimeSpan.Zero
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? "",
        _ => parameter.Value.ToString() ?? ""
    };

    private static bool TrySelect(JsonNode? node, string? path, out JsonNode? selected)
    {
        selected = node;
        if (string.IsNullOrWhiteSpace(path) || path.Trim() is "$")
            return selected is not null;
        var text = path.Trim();
        if (text.StartsWith("$.", StringComparison.Ordinal))
            text = text[2..];
        else if (text.StartsWith('$'))
            return false;

        foreach (var part in text.Split('.'))
        {
            if (selected is not JsonObject obj || !obj.TryGetPropertyValue(part, out selected))
            {
                selected = null;
                return false;
            }
        }

        return selected is not null;
    }

    private static async Task<byte[]?> ReadLimited(HttpContent content, int cap, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
                return buffer.ToArray();
            if (buffer.Length + read > cap)
                return null;
            buffer.Write(chunk, 0, read);
        }
    }

    private static string FirstUpper(string reason) =>
        reason.Length == 0 ? reason : char.ToUpperInvariant(reason[0]) + reason[1..] + (reason.EndsWith('.') ? "" : ".");

    private static DataSourcePage Fail(string reason) => new() { Failure = reason };

    [GeneratedRegex(@"\{(?:param\.)?(?<name>[A-Za-z_][A-Za-z0-9_]*)\}")]
    private static partial Regex UrlToken();
}

static class DataSourceSafety
{
    public static bool IsTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException)
                return true;
            var message = current.Message;
            if (message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
                || message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
                || message.Contains("database is locked", StringComparison.OrdinalIgnoreCase)
                || message.Contains("database is busy", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
