using System.Text.Json;
using System.Text.Json.Nodes;
using ReportCreator.Model;

namespace ReportCreator.Compile;

public static class DataSourceEngine
{
    public static async Task<DataFetchResult> FetchAsync(
        ReportDefinition definition,
        DataSourceSettings settings,
        JsonElement parameters = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(settings);
        definition.DataSources ??= [];
        definition.Parameters ??= [];
        if (definition.DataSources.Count == 0)
            return new DataFetchResult { Data = EmptyObject() };

        if (!TryBind(definition, parameters, out var bound, out var errors))
        {
            return new DataFetchResult
            {
                Data = EmptyObject(),
                Messages = errors,
                ParameterError = true
            };
        }

        var providers = settings.Providers ?? [new SqlDataSourceProvider(), new HttpDataSourceProvider()];
        var root = new JsonObject();
        var messages = new List<string>();
        foreach (var source in definition.DataSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = string.IsNullOrWhiteSpace(source.Name) ? "(unnamed)" : source.Name.Trim();
            if (!TryPrepare(source, bound, settings, out var read, out var prepare))
            {
                root[name] = new JsonArray();
                messages.Add($"Data source '{name}' failed: {prepare}.");
                continue;
            }

            var provider = providers.FirstOrDefault(item => item.Kind == source.Kind);
            if (provider is null)
            {
                root[name] = new JsonArray();
                messages.Add($"Data source '{name}' failed: no provider is registered for {source.Kind.ToString().ToLowerInvariant()}.");
                continue;
            }

            DataSourcePage page;
            try
            {
                page = await provider.ReadAsync(read, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                root[name] = new JsonArray();
                messages.Add($"Data source '{name}' failed: the query failed.");
                continue;
            }

            if (page.Failure is not null || page.Value is null)
            {
                root[name] = new JsonArray();
                messages.Add($"Data source '{name}' failed: {page.Failure ?? "the query failed"}.");
                continue;
            }

            root[name] = Detach(page.Value);
            if (page.Notice is not null)
                messages.Add($"Data source '{name}' {page.Notice}.");
        }

        return new DataFetchResult
        {
            Data = Element(root),
            Messages = messages
        };
    }

    public static async Task<string> CompileAsync(
        ReportDefinition definition,
        JsonElement? data,
        CompileOptions? options = null,
        DataSourceSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        options ??= new CompileOptions();
        if (data is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) })
            return ReportCompiler.Compile(definition, data.Value, options);

        var fetched = await FetchAsync(definition, settings ?? DataSourceSettings.ForHost(), options.Parameters, cancellationToken);
        if (options.Warnings is not null)
        {
            foreach (var message in fetched.Messages)
                options.Warnings.Add(message);
        }

        return ReportCompiler.Compile(definition, fetched.Data, options);
    }

    public static Task<string> TestConnectionAsync(
        DataSource source,
        DataSourceSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        settings ??= DataSourceSettings.ForHost();
        return source.Kind switch
        {
            DataSourceKind.Sql => new SqlDataSourceProvider().TestAsync(source, settings, cancellationToken),
            DataSourceKind.Http => new HttpDataSourceProvider().TestAsync(source, settings, cancellationToken),
            _ => Task.FromResult("The data source kind is not supported.")
        };
    }

    private static bool TryBind(
        ReportDefinition definition,
        JsonElement supplied,
        out Dictionary<string, BoundParameter> bound,
        out List<string> errors)
    {
        bound = new Dictionary<string, BoundParameter>(StringComparer.Ordinal);
        errors = [];
        if (supplied.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Object))
        {
            errors.Add("Report parameters must be a JSON object keyed by parameter name.");
            return false;
        }

        foreach (var parameter in definition.Parameters)
        {
            if (!ParameterRules.IsName(parameter.Name) || !Enum.IsDefined(parameter.Kind))
                continue;

            JsonElement given = default;
            var present = supplied.ValueKind == JsonValueKind.Object
                && supplied.TryGetProperty(parameter.Name, out given)
                && given.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined;
            if (present)
            {
                if (!ParameterValues.TryBind(parameter.Kind, given, out var value))
                {
                    errors.Add($"Parameter '{parameter.Name}' must be {KindWord(parameter.Kind)}.");
                    continue;
                }

                if (parameter.Required && IsBlank(value))
                {
                    errors.Add($"Parameter '{parameter.Name}' is required.");
                    continue;
                }

                bound[parameter.Name] = new BoundParameter(parameter.Kind, value);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(parameter.Default)
                && ParameterValues.TryBind(parameter.Kind, JsonSerializer.SerializeToElement(parameter.Default), out var fallback))
            {
                bound[parameter.Name] = new BoundParameter(parameter.Kind, fallback);
                continue;
            }

            if (parameter.Required)
            {
                errors.Add($"Parameter '{parameter.Name}' is required.");
                continue;
            }

            bound[parameter.Name] = new BoundParameter(parameter.Kind, null);
        }

        return errors.Count == 0;
    }

    private static bool TryPrepare(
        DataSource source,
        Dictionary<string, BoundParameter> bound,
        DataSourceSettings settings,
        out DataSourceRead read,
        out string problem)
    {
        read = null!;
        problem = "";
        if (!Enum.IsDefined(source.Kind))
        {
            problem = "the kind is not supported";
            return false;
        }

        if (DataSourceRules.LooksLikeCredential(source.Connection))
        {
            problem = "the connection must be a name, not a connection string";
            return false;
        }

        var referenced = source.Kind == DataSourceKind.Sql
            ? DataSourceRules.SqlParameters(source.Command)
            : DataSourceRules.UrlParameters(source.Url);
        var parameters = new Dictionary<string, BoundParameter>(StringComparer.Ordinal);
        foreach (var name in referenced)
        {
            if (!bound.TryGetValue(name, out var value))
            {
                problem = $"parameter '{name}' is not declared";
                return false;
            }

            parameters[name] = value;
        }

        var secret = "";
        if (!string.IsNullOrWhiteSpace(source.Connection))
        {
            if (!ParameterRules.IsName(source.Connection))
            {
                problem = "the connection must be a name, not a connection string";
                return false;
            }

            secret = settings.ResolveSecret(source.Connection) ?? "";
            if (secret.Length == 0 && (source.Kind == DataSourceKind.Sql || UrlNeedsBase(source.Url)))
            {
                problem = $"connection '{source.Connection}' is not configured";
                return false;
            }
        }
        else if (source.Kind == DataSourceKind.Sql || UrlNeedsBase(source.Url))
        {
            problem = "a connection name is required";
            return false;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in source.Headers ?? [])
        {
            if (DataSourceRules.LooksLikeCredential(header.Secret) || !ParameterRules.IsName(header.Secret))
            {
                problem = "a header must name a secret";
                return false;
            }

            var value = settings.ResolveSecret(header.Secret);
            if (string.IsNullOrEmpty(value))
            {
                problem = $"secret '{header.Secret}' is not configured";
                return false;
            }

            headers[header.Name] = value;
        }

        if (source.Kind == DataSourceKind.Sql && !DataSourceRules.IsSingleSelect(source.Command))
        {
            problem = "the query must be a single SELECT";
            return false;
        }

        read = new DataSourceRead
        {
            Source = source,
            Settings = settings,
            Parameters = parameters,
            Secret = secret,
            Headers = headers
        };
        return true;
    }

    private static bool UrlNeedsBase(string? url) =>
        !string.IsNullOrWhiteSpace(url) && !url.Contains("://", StringComparison.Ordinal);

    private static bool IsBlank(object? value) =>
        value is null || (value is string text && string.IsNullOrWhiteSpace(text));

    private static string KindWord(ParameterKind kind) => kind switch
    {
        ParameterKind.Int => "an integer",
        ParameterKind.Number or ParameterKind.Decimal => "a number",
        ParameterKind.Date => "a date",
        ParameterKind.Bool => "true or false",
        _ => "text"
    };

    private static JsonNode Detach(JsonNode node) => JsonNode.Parse(node.ToJsonString()) ?? new JsonArray();

    private static JsonElement Element(JsonNode node)
    {
        using var document = JsonDocument.Parse(node.ToJsonString());
        return document.RootElement.Clone();
    }

    private static JsonElement EmptyObject() => Element(new JsonObject());
}
