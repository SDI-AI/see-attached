#pragma warning disable xUnit1051
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ReportCreator.Compile;
using ReportCreator.Model;

namespace ReportCreator.Compile.Tests;

public class DataSourceTests : IAsyncLifetime
{
    private const string Sqlite = "Microsoft.Data.Sqlite";

    public ValueTask InitializeAsync()
    {
        try
        {
            DbProviderFactories.GetFactory(Sqlite);
        }
        catch (ArgumentException)
        {
            DbProviderFactories.RegisterFactory(Sqlite, SqliteFactory.Instance);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public void Save_WritesSchema8OnlyWhenASourceIsPresent()
    {
        var plain = new ReportDefinition { Name = "Plain", SchemaVersion = 1 };
        ReportJson.Write(plain);
        Assert.Equal(1, plain.SchemaVersion);
        Assert.DoesNotContain("dataSources", ReportJson.Write(new ReportDefinition { Name = "Plain", SchemaVersion = 4 }), StringComparison.Ordinal);

        var chart = new ReportDefinition
        {
            SchemaVersion = 2,
            Body = { Blocks = [new ChartBlock { Id = "c", Title = "Units" }] }
        };
        ReportJson.Write(chart);
        Assert.Equal(7, chart.SchemaVersion);

        var sourced = new ReportDefinition
        {
            SchemaVersion = 2,
            Parameters = [new ReportParameter { Name = "id", Kind = ParameterKind.Int, Default = "1" }],
            DataSources =
            [
                new DataSource
                {
                    Name = "lines",
                    Kind = DataSourceKind.Sql,
                    Connection = "Orders",
                    Command = "SELECT sku FROM lines WHERE id = @id"
                }
            ],
            Body = { Blocks = [new ChartBlock { Id = "c", Title = "Units" }] }
        };
        var json = ReportJson.Write(sourced);
        Assert.Equal(8, sourced.SchemaVersion);
        Assert.DoesNotContain("Password", json, StringComparison.Ordinal);
        Assert.DoesNotContain("connectionString", json, StringComparison.OrdinalIgnoreCase);
        var again = ReportJson.Read(json);
        Assert.Equal(8, again.SchemaVersion);
        Assert.Equal("Orders", again.DataSources[0].Connection);
        Assert.Equal(ParameterKind.Int, again.Parameters[0].Kind);
        Assert.Equal("SELECT sku FROM lines WHERE id = @id", again.DataSources[0].Command);
    }

    [Fact]
    public void Validator_RejectsCredentialsAndUnsafeQueries()
    {
        var inline = SqlReport("SELECT sku FROM lines WHERE id = @id", new ReportParameter { Name = "id", Kind = ParameterKind.Int, Default = "1" });
        inline.DataSources[0].Connection = "Server=localhost;Password=secret";
        var inlineErrors = ReportValidator.Validate(inline);
        Assert.Contains(inlineErrors, error => error.Contains("connection string", StringComparison.OrdinalIgnoreCase));

        var batch = SqlReport("SELECT sku FROM lines; DELETE FROM lines", new ReportParameter { Name = "id", Kind = ParameterKind.Int, Default = "1" });
        Assert.Contains(ReportValidator.Validate(batch), error => error.Contains("single SELECT", StringComparison.Ordinal));

        var missing = SqlReport("SELECT sku FROM lines WHERE id = @id");
        Assert.Contains(ReportValidator.Validate(missing), error => error.Contains("@id", StringComparison.Ordinal));

        var passwordUrl = new ReportDefinition
        {
            DataSources =
            [
                new DataSource
                {
                    Name = "rows",
                    Kind = DataSourceKind.Http,
                    Url = "https://user:secret@api.example.test/orders"
                }
            ]
        };
        Assert.Contains(ReportValidator.Validate(passwordUrl), error => error.Contains("password", StringComparison.OrdinalIgnoreCase));

        var badDefault = new ReportDefinition
        {
            Parameters = [new ReportParameter { Name = "qty", Kind = ParameterKind.Int, Default = "1.5" }]
        };
        Assert.Contains(ReportValidator.Validate(badDefault), error => error.Contains("integer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Parameters_UseDefaultsTypesAndRejectABadValue()
    {
        var command = "SELECT @qty AS qty, @price AS price, @name AS name, @when AS sold, @flag AS flag, @copies AS copies";
        var definition = SqlReport(
            command,
            new ReportParameter { Name = "qty", Kind = ParameterKind.Int, Default = "4" },
            new ReportParameter { Name = "price", Kind = ParameterKind.Decimal, Required = true },
            new ReportParameter { Name = "name", Kind = ParameterKind.String, Default = "Lamp" },
            new ReportParameter { Name = "when", Kind = ParameterKind.Date, Default = "2026-03-14" },
            new ReportParameter { Name = "flag", Kind = ParameterKind.Bool, Default = "true" },
            new ReportParameter { Name = "copies", Kind = ParameterKind.Number, Default = "1.5" });
        var recorder = new RecordingProvider();
        var settings = new DataSourceSettings
        {
            Secrets = new Dictionary<string, string> { ["Orders"] = "Data Source=unused" },
            Providers = [recorder]
        };
        var supplied = JsonSerializer.SerializeToElement(new { price = 12.5m, flag = false });
        definition.Parameters.Single(item => item.Name == "flag").Required = true;

        var result = await DataSourceEngine.FetchAsync(definition, settings, supplied);

        Assert.False(result.ParameterError);
        Assert.Empty(result.Messages);
        Assert.Equal(command, recorder.Command);
        Assert.DoesNotContain("12.5", recorder.Command, StringComparison.Ordinal);
        Assert.Equal(4, Assert.IsType<int>(recorder.Seen["qty"].Value));
        Assert.Equal(12.5m, Assert.IsType<decimal>(recorder.Seen["price"].Value));
        Assert.Equal("Lamp", recorder.Seen["name"].Value);
        Assert.Equal(new DateTime(2026, 3, 14), Assert.IsType<DateTime>(recorder.Seen["when"].Value));
        Assert.Equal(false, recorder.Seen["flag"].Value);
        Assert.Equal(1.5m, Assert.IsType<decimal>(recorder.Seen["copies"].Value));

        var bad = await DataSourceEngine.FetchAsync(definition, settings, JsonSerializer.SerializeToElement(new { qty = 1.5, price = 1 }));
        Assert.True(bad.ParameterError);
        Assert.Contains(bad.Messages, message => message.Contains("Parameter 'qty' must be an integer.", StringComparison.Ordinal));
        Assert.Equal(JsonValueKind.Object, bad.Data.ValueKind);
        Assert.Empty(bad.Data.EnumerateObject());

        var required = SqlReport("SELECT @qty AS qty", new ReportParameter { Name = "qty", Kind = ParameterKind.Int, Required = true });
        var called = new RecordingProvider();
        var missing = await DataSourceEngine.FetchAsync(required, new DataSourceSettings
        {
            Secrets = settings.Secrets,
            Providers = [called]
        });
        Assert.True(missing.ParameterError);
        Assert.Contains(missing.Messages, message => message == "Parameter 'qty' is required.");
        Assert.Null(called.Command);

        var blank = SqlReport("SELECT @title AS title", new ReportParameter { Name = "title", Kind = ParameterKind.String, Required = true });
        var blankResult = await DataSourceEngine.FetchAsync(
            blank,
            new DataSourceSettings { Secrets = settings.Secrets, Providers = [new RecordingProvider()] },
            JsonSerializer.SerializeToElement(new { title = "  " }));
        Assert.Contains(blankResult.Messages, message => message == "Parameter 'title' is required.");
    }

    [Fact]
    public async Task Sql_BindsParametersAndDoesNotSpliceThem()
    {
        var path = Seed("CREATE TABLE items (name TEXT NOT NULL); INSERT INTO items (name) VALUES ('Lamp');");
        try
        {
            var definition = SqlReport(
                "SELECT name FROM items WHERE name = @name AND 'keep @gone' = 'keep @gone'",
                new ReportParameter { Name = "name", Kind = ParameterKind.String, Required = true });
            var hostile = "'; DROP TABLE items; --";
            var settings = SqlSettings(path);
            var attacked = await DataSourceEngine.FetchAsync(definition, settings, JsonSerializer.SerializeToElement(new { name = hostile }));

            Assert.Empty(attacked.Messages);
            Assert.Equal(0, attacked.Data.GetProperty("lines").GetArrayLength());
            Assert.Equal(1L, Count(path, "SELECT COUNT(*) FROM items"));

            var matched = await DataSourceEngine.FetchAsync(definition, settings, JsonSerializer.SerializeToElement(new { name = "Lamp" }));
            Assert.Equal("Lamp", matched.Data.GetProperty("lines")[0].GetProperty("name").GetString());

            var or = await DataSourceEngine.FetchAsync(definition, settings, JsonSerializer.SerializeToElement(new { name = "x' OR '1'='1" }));
            Assert.Equal(0, or.Data.GetProperty("lines").GetArrayLength());
            Assert.Equal(1L, Count(path, "SELECT COUNT(*) FROM items"));

            var saved = ReportJson.Write(definition);
            Assert.DoesNotContain(path, saved, StringComparison.Ordinal);
            Assert.DoesNotContain("Data Source", saved, StringComparison.Ordinal);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task Sql_CapsRowsAndTimesOutAndHidesTheConnectionString()
    {
        var path = Seed("""
            CREATE TABLE items (name TEXT NOT NULL);
            INSERT INTO items (name) VALUES ('One'), ('Two'), ('Three'), ('Four'), ('Five');
            """);
        try
        {
            var definition = SqlReport("SELECT name FROM items ORDER BY name", new ReportParameter { Name = "id", Kind = ParameterKind.Int, Default = "1" });
            definition.DataSources[0].Command = "SELECT name FROM items ORDER BY name";
            var capped = await DataSourceEngine.FetchAsync(definition, SqlSettings(path, rows: 2));
            Assert.Equal(2, capped.Data.GetProperty("lines").GetArrayLength());
            Assert.Contains(capped.Messages, message => message.Contains("more than 2 rows", StringComparison.Ordinal));

            definition.DataSources[0].Command = "SELECT missing FROM items";
            var settings = SqlSettings(path);
            settings = new DataSourceSettings
            {
                Secrets = new Dictionary<string, string> { ["Orders"] = $"Data Source={path};Password=super-secret-value" },
                CommandTimeout = TimeSpan.FromSeconds(5),
                MaxRows = 20
            };
            var failed = await DataSourceEngine.FetchAsync(definition, settings);
            Assert.Contains(failed.Messages, message => message.Contains("lines", StringComparison.Ordinal) && message.Contains("failed", StringComparison.Ordinal));
            Assert.DoesNotContain("super-secret-value", string.Join(" ", failed.Messages), StringComparison.Ordinal);
            Assert.Equal(0, failed.Data.GetProperty("lines").GetArrayLength());

            var warnings = new List<string>();
            var html = await DataSourceEngine.CompileAsync(definition, data: null, new CompileOptions { Warnings = warnings }, settings);
            Assert.Contains("Pick list", html, StringComparison.Ordinal);
            Assert.NotEmpty(warnings);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task Sql_TimesOutWhenTheDatabaseIsLocked()
    {
        var path = Seed("CREATE TABLE hold (id INTEGER NOT NULL); INSERT INTO hold (id) VALUES (1);");
        await using var holder = new SqliteConnection($"Data Source={path}");
        await holder.OpenAsync();
        await using (var begin = holder.CreateCommand())
        {
            begin.CommandText = "BEGIN EXCLUSIVE";
            await begin.ExecuteNonQueryAsync();
        }

        try
        {
            var definition = SqlReport("SELECT id FROM hold");
            var started = DateTime.UtcNow;
            var result = await DataSourceEngine.FetchAsync(definition, new DataSourceSettings
            {
                Secrets = new Dictionary<string, string> { ["Orders"] = $"Data Source={path};Default Timeout=1" },
                CommandTimeout = TimeSpan.FromSeconds(1),
                MaxRows = 20
            });
            var elapsed = DateTime.UtcNow - started;
            Assert.Contains(result.Messages, message => message.Contains("timed out", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0, result.Data.GetProperty("lines").GetArrayLength());
            Assert.InRange(elapsed.TotalMilliseconds, 400, 8000);
        }
        finally
        {
            await using var rollback = holder.CreateCommand();
            rollback.CommandText = "ROLLBACK";
            await rollback.ExecuteNonQueryAsync();
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task Fetch_RefusesAWriteAndAnInlineConnectionString()
    {
        var path = Seed("CREATE TABLE items (name TEXT NOT NULL); INSERT INTO items (name) VALUES ('Lamp');");
        try
        {
            var definition = SqlReport("DELETE FROM items");
            var recorder = new RecordingProvider();
            var deleted = await DataSourceEngine.FetchAsync(definition, new DataSourceSettings
            {
                Secrets = new Dictionary<string, string> { ["Orders"] = $"Data Source={path}" },
                Providers = [recorder]
            });
            Assert.Contains(deleted.Messages, message => message.Contains("single SELECT", StringComparison.Ordinal));
            Assert.Null(recorder.Command);
            Assert.Equal(1L, Count(path, "SELECT COUNT(*) FROM items"));

            definition.DataSources[0].Command = "SELECT name FROM items";
            definition.DataSources[0].Connection = "Server=db;Password=secret";
            var inline = await DataSourceEngine.FetchAsync(definition, new DataSourceSettings { Providers = [recorder] });
            Assert.Contains(inline.Messages, message => message.Contains("connection string", StringComparison.OrdinalIgnoreCase));
            Assert.Null(recorder.Command);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task Http_EnforcesTheAllowListSizeTimeoutAndEncoding()
    {
        await using var server = new Loopback();
        server.Handle = request =>
        {
            var name = request.QueryString["name"];
            var body = request.RawUrl?.Contains("/big", StringComparison.Ordinal) == true
                ? "{\"rows\":\"" + new string('x', 4000) + "\"}"
                : "{\"rows\":[{\"sku\":\"LAMP-1\",\"name\":" + JsonSerializer.Serialize(name) + "}]}";
            var delay = request.RawUrl?.Contains("/slow", StringComparison.Ordinal) == true ? 2000 : 0;
            return (200, body, delay);
        };
        var settings = new DataSourceSettings
        {
            Secrets = new Dictionary<string, string> { ["CatalogKey"] = "synthetic-key" },
            AllowedHosts = ["127.0.0.1"],
            MaxResponseBytes = 1_048_576,
            HttpTimeout = TimeSpan.FromSeconds(5)
        };
        var definition = HttpReport(server.Port, "/items?name={name}", "rows");

        var fetched = await DataSourceEngine.FetchAsync(definition, settings, JsonSerializer.SerializeToElement(new { name = "a b&c" }));
        Assert.Empty(fetched.Messages);
        Assert.Equal("LAMP-1", fetched.Data.GetProperty("lines")[0].GetProperty("sku").GetString());
        Assert.Contains("name=a%20b%26c", server.Hits[0].Raw, StringComparison.Ordinal);
        Assert.Equal("synthetic-key", server.Hits[0].Key);
        var saved = ReportJson.Write(definition);
        Assert.DoesNotContain("synthetic-key", saved, StringComparison.Ordinal);

        var blocked = await DataSourceEngine.FetchAsync(definition, new DataSourceSettings
        {
            Secrets = settings.Secrets,
            AllowedHosts = ["api.example.test"]
        }, JsonSerializer.SerializeToElement(new { name = "Lamp" }));
        Assert.Contains(blocked.Messages, message => message.Contains("not allowed", StringComparison.Ordinal));
        Assert.Equal(0, blocked.Data.GetProperty("lines").GetArrayLength());
        Assert.Single(server.Hits);

        definition.DataSources[0].Headers = [];
        definition.DataSources[0].Url = $"http://127.0.0.1:{server.Port}/big";
        var huge = await DataSourceEngine.FetchAsync(definition, new DataSourceSettings
        {
            AllowedHosts = ["127.0.0.1"],
            MaxResponseBytes = 1024
        });
        Assert.Contains(huge.Messages, message => message.Contains("larger than the limit", StringComparison.Ordinal));
        Assert.Equal(0, huge.Data.GetProperty("lines").GetArrayLength());

        definition.DataSources[0].Url = $"http://127.0.0.1:{server.Port}/slow";
        var slow = await DataSourceEngine.FetchAsync(definition, new DataSourceSettings
        {
            AllowedHosts = ["127.0.0.1"],
            HttpTimeout = TimeSpan.FromMilliseconds(200),
            MaxResponseBytes = 1_048_576
        });
        Assert.Contains(slow.Messages, message => message.Contains("timed out", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, slow.Data.GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task Sources_MergeAndDirectDataOverridesThem()
    {
        var path = Seed("CREATE TABLE ticket (id INTEGER NOT NULL, buyer TEXT NOT NULL, city TEXT NOT NULL); INSERT INTO ticket (id, buyer, city) VALUES (7, 'Sample Buyer', 'Sample City');");
        await using var server = new Loopback();
        server.Handle = _ => (200, "{\"rows\":[{\"sku\":\"LAMP-1\",\"qty\":2}]}", 0);
        try
        {
            var definition = new ReportDefinition
            {
                Name = "Pick list",
                Parameters = [new ReportParameter { Name = "orderId", Kind = ParameterKind.Int, Default = "7" }],
                DataSources =
                [
                    new DataSource
                    {
                        Name = "ticket",
                        Kind = DataSourceKind.Sql,
                        Connection = "Orders",
                        Provider = Sqlite,
                        Command = "SELECT buyer, city FROM ticket WHERE id = @orderId"
                    },
                    new DataSource
                    {
                        Name = "lines",
                        Kind = DataSourceKind.Http,
                        Url = $"http://127.0.0.1:{server.Port}/orders/{{orderId}}/lines",
                        JsonPath = "rows",
                        Headers = [new DataSourceHeader { Name = "X-Api-Key", Secret = "CatalogKey" }]
                    }
                ],
                Body = new Band
                {
                    Blocks =
                    [
                        new RepeatBlock
                        {
                            Id = "who",
                            DataPath = "ticket",
                            Blocks = [new TextBlock { Id = "buyer", Text = "{item.buyer} {item.city}" }]
                        },
                        new TableBlock
                        {
                            Id = "lines",
                            DataPath = "lines",
                            Columns =
                            [
                                new TableColumn { Header = "Sku", Path = "sku" },
                                new TableColumn { Header = "Qty", Path = "qty" }
                            ]
                        }
                    ]
                }
            };
            var settings = new DataSourceSettings
            {
                Secrets = new Dictionary<string, string>
                {
                    ["Orders"] = $"Data Source={path}",
                    ["CatalogKey"] = "synthetic-key"
                },
                AllowedHosts = ["127.0.0.1"]
            };
            var warnings = new List<string>();
            var html = await DataSourceEngine.CompileAsync(definition, data: null, new CompileOptions { Warnings = warnings }, settings);
            Assert.Empty(warnings);
            Assert.Contains("Sample Buyer", html, StringComparison.Ordinal);
            Assert.Contains("Sample City", html, StringComparison.Ordinal);
            Assert.Contains("LAMP-1", html, StringComparison.Ordinal);
            Assert.Equal("synthetic-key", server.Hits[0].Key);

            definition.DataSources[0].Command = "SELECT missing FROM ticket";
            var partial = await DataSourceEngine.FetchAsync(definition, settings);
            Assert.Contains(partial.Messages, message => message.Contains("ticket", StringComparison.Ordinal) && message.Contains("failed", StringComparison.Ordinal));
            Assert.Equal(0, partial.Data.GetProperty("ticket").GetArrayLength());
            Assert.Equal("LAMP-1", partial.Data.GetProperty("lines")[0].GetProperty("sku").GetString());

            var before = server.Hits.Count;
            var data = JsonSerializer.SerializeToElement(new
            {
                ticket = new[] { new { buyer = "Override Buyer", city = "Override City" } },
                lines = new[] { new { sku = "BOX-9", qty = 1 } }
            });
            var replaced = await DataSourceEngine.CompileAsync(definition, data, new CompileOptions(), settings);
            Assert.Contains("Override Buyer", replaced, StringComparison.Ordinal);
            Assert.Contains("BOX-9", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("LAMP-1", replaced, StringComparison.Ordinal);
            Assert.Equal(before, server.Hits.Count);

            var missing = Path.Combine(Path.GetTempPath(), "see-attached-missing-" + Guid.NewGuid().ToString("N") + ".db");
            definition.DataSources[0].Command = "SELECT buyer FROM ticket";
            var sync = ReportCompiler.Compile(definition, data);
            Assert.Contains("Override Buyer", sync, StringComparison.Ordinal);
            Assert.False(File.Exists(missing));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task RequiredParameter_IsReportedAndTheReportStillCompiles()
    {
        await using var server = new Loopback();
        var definition = HttpReport(server.Port, "/orders/{orderId}", "rows");
        definition.Parameters = [new ReportParameter { Name = "orderId", Kind = ParameterKind.Int, Required = true }];
        var warnings = new List<string>();
        var html = await DataSourceEngine.CompileAsync(definition, data: null, new CompileOptions { Warnings = warnings }, new DataSourceSettings
        {
            AllowedHosts = ["127.0.0.1"]
        });

        Assert.Contains(warnings, message => message == "Parameter 'orderId' is required.");
        Assert.Contains("Pick list", html, StringComparison.Ordinal);
        Assert.Empty(server.Hits);
    }

    [Fact]
    public void NoticeFixture_PrintsTheParameterAndKeepsSchema1()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "notice");
        var definition = ReportJson.Read(File.ReadAllText(Path.Combine(root, "definition.json")));
        var data = ReportJson.ReadData(File.ReadAllText(Path.Combine(root, "data.json")));
        var html = ReportCompiler.Compile(definition, data, new CompileOptions
        {
            Culture = CultureInfo.GetCultureInfo("en-US"),
            Parameters = JsonSerializer.SerializeToElement(new { heading = "Sample heading" })
        });

        Assert.Equal(1, definition.SchemaVersion);
        Assert.Contains("Sample heading", html, StringComparison.Ordinal);
        Assert.Contains("This is a sample line.", html, StringComparison.Ordinal);
        ReportJson.Write(definition);
        Assert.Equal(1, definition.SchemaVersion);
        Assert.DoesNotContain("dataSources", ReportJson.Write(definition), StringComparison.Ordinal);
    }

    [Fact]
    public void IntParameter_PrintsFromItsDefault()
    {
        var definition = new ReportDefinition
        {
            Parameters = [new ReportParameter { Name = "qty", Kind = ParameterKind.Int, Default = "4", Required = true }],
            Body = { Blocks = [new TextBlock { Id = "t", Text = "Qty {param.qty}" }] }
        };
        var html = ReportCompiler.Compile(definition, default);
        Assert.Contains("Qty 4", html, StringComparison.Ordinal);
    }

    private static ReportDefinition SqlReport(string command, params ReportParameter[] parameters) => new()
    {
        Name = "Pick list",
        Parameters = parameters.ToList(),
        DataSources =
        [
            new DataSource
            {
                Name = "lines",
                Kind = DataSourceKind.Sql,
                Connection = "Orders",
                Provider = Sqlite,
                Command = command
            }
        ]
    };

    private static ReportDefinition HttpReport(int port, string pathAndQuery, string jsonPath) => new()
    {
        Name = "Pick list",
        Parameters = [new ReportParameter { Name = "name", Kind = ParameterKind.String, Default = "Lamp" }, new ReportParameter { Name = "orderId", Kind = ParameterKind.Int, Default = "7" }],
        DataSources =
        [
            new DataSource
            {
                Name = "lines",
                Kind = DataSourceKind.Http,
                Url = $"http://127.0.0.1:{port}{pathAndQuery}",
                JsonPath = jsonPath,
                Headers = [new DataSourceHeader { Name = "X-Api-Key", Secret = "CatalogKey" }]
            }
        ]
    };

    private static DataSourceSettings SqlSettings(string path, int rows = 20, TimeSpan? timeout = null) => new()
    {
        Secrets = new Dictionary<string, string> { ["Orders"] = $"Data Source={path}" },
        CommandTimeout = timeout ?? TimeSpan.FromSeconds(5),
        MaxRows = rows
    };

    private static string Seed(string sql)
    {
        var path = Path.Combine(Path.GetTempPath(), "see-attached-" + Guid.NewGuid().ToString("N") + ".db");
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
        return path;
    }

    private static long Count(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    private static void DeleteDatabase(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                File.Delete(path + suffix);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class RecordingProvider : IDataSourceProvider
    {
        public DataSourceKind Kind => DataSourceKind.Sql;

        public string? Command { get; private set; }

        public IReadOnlyDictionary<string, BoundParameter> Seen { get; private set; } = new Dictionary<string, BoundParameter>();

        public Task<DataSourcePage> ReadAsync(DataSourceRead read, CancellationToken cancellationToken)
        {
            Command = read.Source.Command;
            Seen = read.Parameters;
            var row = new JsonObject();
            foreach (var pair in read.Parameters)
            {
                row[pair.Key] = pair.Value.Value switch
                {
                    null => null,
                    bool flag => JsonValue.Create(flag),
                    int integer => JsonValue.Create(integer),
                    decimal number => JsonValue.Create(number),
                    DateTime date => JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    _ => JsonValue.Create(pair.Value.Value.ToString())
                };
            }

            var rows = new JsonArray();
            rows.Add(row);
            return Task.FromResult(new DataSourcePage { Value = rows });
        }
    }

    private sealed class Loopback : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        public int Port { get; }
        public List<(string Raw, string? Key)> Hits { get; } = [];
        public Func<HttpListenerRequest, (int Status, string Body, int DelayMs)> Handle { get; set; } = _ => (200, "{}", 0);

        public Loopback()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Accept();
        }

        private async Task Accept()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception) when (!_listener.IsListening)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (HttpListenerException)
                {
                    break;
                }

                _ = Task.Run(() => Answer(context));
            }
        }

        private async Task Answer(HttpListenerContext context)
        {
            try
            {
                Hits.Add((context.Request.RawUrl ?? "", context.Request.Headers["X-Api-Key"]));
                var (status, body, delay) = Handle(context.Request);
                if (delay > 0)
                    await Task.Delay(delay);
                var bytes = Encoding.UTF8.GetBytes(body);
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
                context.Response.OutputStream.Close();
            }
            catch (Exception)
            {
                try
                {
                    context.Response.Abort();
                }
                catch (Exception)
                {
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Close();
            return ValueTask.CompletedTask;
        }
    }
}
