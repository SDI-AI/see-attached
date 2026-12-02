using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using ReportCreator.Model;

namespace ReportCreator.Compile;

public sealed class DataSourceSettings
{
    public const int DefaultMaxRows = 1000;

    public const int DefaultMaxBytes = 1_048_576;

    public IConfiguration? Configuration { get; init; }

    // Explicit values win over configuration and environment variables. Tests use this.
    public IReadOnlyDictionary<string, string>? Secrets { get; init; }

    // When set, these replace the built-in SQL and HTTP providers.
    public IReadOnlyList<IDataSourceProvider>? Providers { get; init; }

    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan HttpTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxRows { get; init; } = DefaultMaxRows;

    public int MaxResponseBytes { get; init; } = DefaultMaxBytes;

    // HTTP hosts the report may call. An empty list allows none.
    public IReadOnlyCollection<string> AllowedHosts { get; init; } = [];

    // Optional. The built-in handler does not follow redirects.
    public HttpMessageHandler? HttpHandler { get; init; }

    public int RowCap => MaxRows is > 0 and <= 10_000 ? MaxRows : DefaultMaxRows;

    public int ByteCap => MaxResponseBytes is >= 256 and <= 10_000_000 ? MaxResponseBytes : DefaultMaxBytes;

    public TimeSpan SqlTimeout => Clamp(CommandTimeout, TimeSpan.FromSeconds(30));

    public TimeSpan WebTimeout => Clamp(HttpTimeout, TimeSpan.FromSeconds(30));

    public string? ResolveSecret(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (Secrets is not null && Secrets.TryGetValue(name, out var direct) && !string.IsNullOrEmpty(direct))
            return direct;
        if (Configuration is not null)
        {
            var configured = Configuration[$"ReportCreator:Secrets:{name}"];
            if (!string.IsNullOrEmpty(configured))
                return configured;
            var connection = Configuration.GetConnectionString(name);
            if (!string.IsNullOrEmpty(connection))
                return connection;
        }

        var fromEnv = Environment.GetEnvironmentVariable("REPORTCREATOR_SECRET_" + name);
        return string.IsNullOrEmpty(fromEnv) ? null : fromEnv;
    }

    public static DataSourceSettings ForHost(IConfiguration? configuration = null, int? maxRows = null) =>
        new()
        {
            Configuration = configuration,
            AllowedHosts = Hosts(configuration?["ReportCreator:HttpHosts"]
                ?? Environment.GetEnvironmentVariable("REPORTCREATOR_HTTP_HOSTS")),
            MaxRows = maxRows is > 0 and <= 10_000 ? maxRows.Value : DefaultMaxRows
        };

    public static bool HostAllowed(Uri uri, IReadOnlyCollection<string> allowed)
    {
        var host = uri.IdnHost.Trim().TrimEnd('.');
        foreach (var entry in allowed)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            var item = entry.Trim().TrimEnd('.');
            if (item.Contains(':'))
            {
                var expected = host + ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (string.Equals(item, expected, StringComparison.OrdinalIgnoreCase))
                    return true;
                continue;
            }

            if (string.Equals(item, host, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static IReadOnlyCollection<string> Hosts(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static TimeSpan Clamp(TimeSpan value, TimeSpan fallback) =>
        value < TimeSpan.FromMilliseconds(50) || value > TimeSpan.FromMinutes(2) ? fallback : value;
}

public interface IDataSourceProvider
{
    DataSourceKind Kind { get; }

    Task<DataSourcePage> ReadAsync(DataSourceRead read, CancellationToken cancellationToken);
}

public sealed class DataSourceRead
{
    public required DataSource Source { get; init; }

    public required DataSourceSettings Settings { get; init; }

    public required IReadOnlyDictionary<string, BoundParameter> Parameters { get; init; }

    // Resolved connection string or base URL. Never written back to the report.
    public required string Secret { get; init; }

    // Header name to the resolved secret value.
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
}

public readonly record struct BoundParameter(ParameterKind Kind, object? Value);

public sealed class DataSourcePage
{
    public JsonNode? Value { get; init; }

    // Short reason. The caller turns this into an empty dataset.
    public string? Failure { get; init; }

    // The value is kept. Used when a cap trims the rows.
    public string? Notice { get; init; }
}

public sealed class DataFetchResult
{
    public required JsonElement Data { get; init; }

    public IReadOnlyList<string> Messages { get; init; } = [];

    public bool ParameterError { get; init; }
}
