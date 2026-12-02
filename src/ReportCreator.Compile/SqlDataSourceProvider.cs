using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using ReportCreator.Model;

namespace ReportCreator.Compile;

public sealed class SqlDataSourceProvider : IDataSourceProvider
{
    public DataSourceKind Kind => DataSourceKind.Sql;

    public async Task<DataSourcePage> ReadAsync(DataSourceRead read, CancellationToken cancellationToken)
    {
        if (!DataSourceRules.IsSingleSelect(read.Source.Command))
            return Fail("the query must be a single SELECT");

        await using var connection = await OpenAsync(read, cancellationToken);
        if (connection is null)
            return Fail(LastFailure);

        await using var command = connection.CreateCommand();
        command.CommandText = read.Source.Command;
        command.CommandType = CommandType.Text;
        command.CommandTimeout = Seconds(read.Settings.SqlTimeout);
        foreach (var pair in read.Parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@" + pair.Key;
            parameter.Value = pair.Value.Value ?? DBNull.Value;
            parameter.DbType = pair.Value.Kind switch
            {
                ParameterKind.Int => DbType.Int32,
                ParameterKind.Number or ParameterKind.Decimal => DbType.Decimal,
                ParameterKind.Bool => DbType.Boolean,
                ParameterKind.Date => DbType.DateTime,
                _ => DbType.String
            };
            command.Parameters.Add(parameter);
        }

        try
        {
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, cancellationToken);
            var rows = new JsonArray();
            var cap = read.Settings.RowCap;
            var extra = false;
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count >= cap)
                {
                    extra = true;
                    break;
                }

                rows.Add(ReadRow(reader));
            }

            return new DataSourcePage
            {
                Value = rows,
                Notice = extra ? $"has more than {cap.ToString(CultureInfo.InvariantCulture)} rows. The first {cap.ToString(CultureInfo.InvariantCulture)} are kept" : null
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail("the query timed out");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Fail(DataSourceSafety.IsTimeout(exception) ? "the query timed out" : "the query failed");
        }
    }

    public async Task<string> TestAsync(DataSource source, DataSourceSettings settings, CancellationToken cancellationToken)
    {
        if (DataSourceRules.LooksLikeCredential(source.Connection))
            return "The report cannot hold a connection string.";
        if (!ParameterRules.IsName(source.Connection))
            return "Name a connection such as Orders.";

        var secret = settings.ResolveSecret(source.Connection);
        if (string.IsNullOrWhiteSpace(secret))
            return $"Connection '{source.Connection}' is not configured.";

        var read = new DataSourceRead
        {
            Source = new DataSource
            {
                Name = source.Name,
                Kind = DataSourceKind.Sql,
                Connection = source.Connection,
                Provider = source.Provider,
                Command = "SELECT 1"
            },
            Settings = settings,
            Parameters = new Dictionary<string, BoundParameter>(),
            Secret = secret,
            Headers = new Dictionary<string, string>()
        };
        await using var connection = await OpenAsync(read, cancellationToken);
        if (connection is null)
            return Sentence(LastFailure);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.CommandTimeout = Seconds(settings.SqlTimeout);
            await command.ExecuteScalarAsync(cancellationToken);
            return "Connected.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return DataSourceSafety.IsTimeout(exception) ? "The query timed out." : "Could not open the connection.";
        }
    }

    private string LastFailure { get; set; } = "Could not open the connection.";

    private async Task<DbConnection?> OpenAsync(DataSourceRead read, CancellationToken cancellationToken)
    {
        var providerName = string.IsNullOrWhiteSpace(read.Source.Provider)
            ? DataSource.DefaultSqlProvider
            : read.Source.Provider.Trim();
        if (!DataSourceRules.IsProviderName(providerName))
        {
            LastFailure = "the provider name is not allowed";
            return null;
        }

        if (providerName == DataSource.DefaultSqlProvider)
            EnsureSqlClient();

        DbProviderFactory factory;
        try
        {
            factory = DbProviderFactories.GetFactory(providerName);
        }
        catch (ArgumentException)
        {
            LastFailure = $"the provider '{providerName}' is not registered";
            return null;
        }

        var connection = factory.CreateConnection();
        if (connection is null)
        {
            LastFailure = $"the provider '{providerName}' is not registered";
            return null;
        }

        try
        {
            connection.ConnectionString = read.Secret;
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await connection.DisposeAsync();
            throw;
        }
        catch (Exception exception)
        {
            await connection.DisposeAsync();
            LastFailure = DataSourceSafety.IsTimeout(exception) ? "the query timed out" : "could not open the connection";
            return null;
        }
    }

    private static JsonObject ReadRow(DbDataReader reader)
    {
        var row = new JsonObject();
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < reader.FieldCount; index++)
        {
            var name = ColumnName(reader.GetName(index), index, used);
            row[name] = Box(reader.IsDBNull(index) ? null : reader.GetValue(index));
        }

        return row;
    }

    private static string ColumnName(string? name, int index, HashSet<string> used)
    {
        var raw = string.IsNullOrWhiteSpace(name) ? "column" + (index + 1).ToString(CultureInfo.InvariantCulture) : name.Trim();
        var unique = raw;
        var suffix = 2;
        while (!used.Add(unique))
        {
            unique = raw + suffix.ToString(CultureInfo.InvariantCulture);
            suffix++;
        }

        return unique;
    }

    private static JsonNode? Box(object? value)
    {
        if (value is null || value is DBNull)
            return null;
        if (value is bool flag)
            return JsonValue.Create(flag);
        if (value is byte or sbyte or short or ushort or int or uint or long)
            return JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture));
        if (value is decimal number)
            return JsonValue.Create(number);
        if (value is float single && float.IsFinite(single))
            return JsonValue.Create(single);
        if (value is double wider && double.IsFinite(wider))
            return JsonValue.Create(wider);
        if (value is DateTime date)
        {
            var written = date.TimeOfDay == TimeSpan.Zero
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            return JsonValue.Create(written);
        }

        if (value is DateTimeOffset stamp)
            return JsonValue.Create(stamp.ToString("yyyy-MM-dd'T'HH:mm:ssK", CultureInfo.InvariantCulture));
        if (value is Guid id)
            return JsonValue.Create(id.ToString("D"));
        if (value is byte[] bytes)
            return JsonValue.Create(bytes.Length <= 1024 ? Convert.ToBase64String(bytes) : "");
        if (value is string text)
            return JsonValue.Create(text);
        return JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
    }

    private static string Sentence(string reason) =>
        reason.Length == 0 ? reason : char.ToUpperInvariant(reason[0]) + reason[1..] + ".";

    private static int Seconds(TimeSpan timeout)
    {
        var seconds = (int)Math.Ceiling(timeout.TotalSeconds);
        return seconds < 1 ? 1 : seconds;
    }

    private static void EnsureSqlClient()
    {
        try
        {
            DbProviderFactories.GetFactory(DataSource.DefaultSqlProvider);
        }
        catch (ArgumentException)
        {
            try
            {
                DbProviderFactories.RegisterFactory(DataSource.DefaultSqlProvider, SqlClientFactory.Instance);
            }
            catch (ArgumentException)
            {
            }
        }
    }

    private static DataSourcePage Fail(string reason) => new() { Failure = reason };
}
