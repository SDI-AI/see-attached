using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using ReportCreator.Compile;
using ReportCreator.Model;

namespace ReportCreator.Builder;

public partial class DataSourcesWindow : Window
{
    private readonly List<DataSource> _sources;
    private readonly List<ReportParameter> _parameters;
    private readonly Dictionary<string, string> _previewValues = new(StringComparer.Ordinal);
    private DataSource? _source;
    private ReportParameter? _parameter;
    private bool _suppress;

    public DataSourcesWindow(IReadOnlyList<ReportParameter> parameters, IReadOnlyList<DataSource> sources)
    {
        InitializeComponent();
        _parameters = parameters.Select(Clone).ToList();
        _sources = sources.Select(Clone).ToList();
        KindBox.ItemsSource = Enum.GetValues<ParameterKind>();
        SourceList.ItemsSource = _sources;
        ParameterList.ItemsSource = _parameters;
        if (_sources.Count > 0)
            SourceList.SelectedIndex = 0;
        else
            ShowSource(null);
        if (_parameters.Count > 0)
            ParameterList.SelectedIndex = 0;
        else
            ShowParameter(null);
    }

    public List<ReportParameter> Parameters => _parameters;

    public List<DataSource> Sources => _sources;

    private void AddSql_Click(object sender, RoutedEventArgs e)
    {
        if (_parameters.All(parameter => parameter.Name != "id"))
        {
            SaveParameter();
            var parameter = new ReportParameter { Name = "id", Kind = ParameterKind.Int, Default = "1" };
            _parameters.Add(parameter);
            RefreshParameters(parameter);
        }

        Add(new DataSource
        {
            Name = Unique("lines"),
            Kind = DataSourceKind.Sql,
            Connection = "Orders",
            Command = "SELECT id FROM sample WHERE id = @id"
        });
    }

    private void AddHttp_Click(object sender, RoutedEventArgs e) => Add(new DataSource
    {
        Name = Unique("rows"),
        Kind = DataSourceKind.Http,
        Url = "https://api.example.test/items",
        JsonPath = "rows"
    });

    private void Add(DataSource source)
    {
        SaveSource();
        _sources.Add(source);
        RefreshSources(source);
    }

    private void RemoveSource_Click(object sender, RoutedEventArgs e)
    {
        if (SourceList.SelectedItem is not DataSource source)
            return;
        _source = null;
        _sources.Remove(source);
        RefreshSources(_sources.FirstOrDefault());
    }

    private void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        SaveSource();
        ShowSource(SourceList.SelectedItem as DataSource);
    }

    private void AddParameter_Click(object sender, RoutedEventArgs e)
    {
        SaveParameter();
        var parameter = new ReportParameter { Name = UniqueParameter("region"), Kind = ParameterKind.String };
        _parameters.Add(parameter);
        RefreshParameters(parameter);
    }

    private void RemoveParameter_Click(object sender, RoutedEventArgs e)
    {
        if (ParameterList.SelectedItem is not ReportParameter parameter)
            return;
        _previewValues.Remove(parameter.Name);
        _parameter = null;
        _parameters.Remove(parameter);
        RefreshParameters(_parameters.FirstOrDefault());
    }

    private void ParameterList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        SaveParameter();
        ShowParameter(ParameterList.SelectedItem as ReportParameter);
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        SaveSource();
        SaveParameter();
        if (_source is null)
            return;
        await RunAsync(async () =>
        {
            ResultBox.Text = await DataSourceEngine.TestConnectionAsync(_source, HostSettings());
        });
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        SaveSource();
        SaveParameter();
        var probe = new ReportDefinition
        {
            Name = "Preview",
            Parameters = _parameters,
            DataSources = _sources
        };
        await RunAsync(async () =>
        {
            var result = await DataSourceEngine.FetchAsync(probe, HostSettings(), PreviewParameters());
            var json = JsonSerializer.Serialize(result.Data, ReportJson.Options);
            ResultBox.Text = result.Messages.Count == 0
                ? json
                : string.Join(Environment.NewLine, result.Messages) + Environment.NewLine + json;
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        TestButton.IsEnabled = false;
        PreviewButton.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            ResultBox.Text = exception.Message;
        }
        finally
        {
            TestButton.IsEnabled = true;
            PreviewButton.IsEnabled = true;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        SaveSource();
        SaveParameter();
        var probe = new ReportDefinition
        {
            Name = "Preview",
            Parameters = _parameters,
            DataSources = _sources
        };
        var errors = ReportValidator.Validate(probe).ToList();
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Data sources");
            return;
        }

        DialogResult = true;
    }

    private void SaveSource()
    {
        if (_source is null)
            return;
        _source.Name = NameBox.Text.Trim();
        _source.Connection = ConnectionBox.Text.Trim();
        if (_source.Kind == DataSourceKind.Sql)
        {
            _source.Provider = string.IsNullOrWhiteSpace(ProviderBox.Text) ? null : ProviderBox.Text.Trim();
            _source.Command = CommandBox.Text.Trim();
            _source.Url = null;
            _source.JsonPath = null;
            _source.Headers = null;
        }
        else
        {
            _source.Provider = null;
            _source.Command = null;
            _source.Url = UrlBox.Text.Trim();
            _source.JsonPath = string.IsNullOrWhiteSpace(PathBox.Text) ? null : PathBox.Text.Trim();
            _source.Headers = ReadHeaders();
        }
    }

    private void ShowSource(DataSource? source)
    {
        _suppress = true;
        _source = source;
        var sql = source?.Kind == DataSourceKind.Sql;
        SqlPanel.Visibility = sql ? Visibility.Visible : Visibility.Collapsed;
        HttpPanel.Visibility = source is null || sql ? Visibility.Collapsed : Visibility.Visible;
        NameBox.Text = source?.Name ?? "";
        ConnectionBox.Text = source?.Connection ?? "";
        ProviderBox.Text = source?.Provider ?? "";
        CommandBox.Text = source?.Command ?? "";
        UrlBox.Text = source?.Url ?? "";
        PathBox.Text = source?.JsonPath ?? "";
        HeaderBox.Text = source?.Headers is null
            ? ""
            : string.Join(Environment.NewLine, source.Headers.Select(header => header.Name + " " + header.Secret));
        NameBox.IsEnabled = source is not null;
        ConnectionBox.IsEnabled = source is not null;
        TestButton.IsEnabled = source is not null;
        PreviewButton.IsEnabled = _sources.Count > 0;
        _suppress = false;
    }

    private List<DataSourceHeader>? ReadHeaders()
    {
        var headers = new List<DataSourceHeader>();
        foreach (var line in HeaderBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            headers.Add(new DataSourceHeader
            {
                Name = parts[0],
                Secret = parts.Length > 1 ? parts[1] : ""
            });
        }

        return headers.Count == 0 ? null : headers;
    }

    private void SaveParameter()
    {
        if (_parameter is null)
            return;
        var previous = _parameter.Name;
        _parameter.Name = ParameterNameBox.Text.Trim();
        if (KindBox.SelectedItem is ParameterKind kind)
            _parameter.Kind = kind;
        _parameter.Default = string.IsNullOrWhiteSpace(DefaultBox.Text) ? null : DefaultBox.Text.Trim();
        _parameter.Required = RequiredBox.IsChecked == true;
        if (_previewValues.TryGetValue(previous, out var preview) && previous != _parameter.Name)
            _previewValues.Remove(previous);
        _previewValues[_parameter.Name] = PreviewValueBox.Text;
    }

    private void ShowParameter(ReportParameter? parameter)
    {
        _suppress = true;
        _parameter = parameter;
        ParameterNameBox.Text = parameter?.Name ?? "";
        KindBox.SelectedItem = parameter?.Kind ?? ParameterKind.String;
        DefaultBox.Text = parameter?.Default ?? "";
        RequiredBox.IsChecked = parameter?.Required == true;
        PreviewValueBox.Text = parameter is not null && _previewValues.TryGetValue(parameter.Name, out var preview) ? preview : "";
        var enabled = parameter is not null;
        ParameterNameBox.IsEnabled = enabled;
        KindBox.IsEnabled = enabled;
        DefaultBox.IsEnabled = enabled;
        RequiredBox.IsEnabled = enabled;
        PreviewValueBox.IsEnabled = enabled;
        _suppress = false;
    }

    private void RefreshSources(DataSource? select)
    {
        _suppress = true;
        SourceList.ItemsSource = null;
        SourceList.ItemsSource = _sources;
        SourceList.SelectedItem = select;
        _suppress = false;
        ShowSource(select);
    }

    private void RefreshParameters(ReportParameter? select)
    {
        _suppress = true;
        ParameterList.ItemsSource = null;
        ParameterList.ItemsSource = _parameters;
        ParameterList.SelectedItem = select;
        _suppress = false;
        ShowParameter(select);
    }

    private JsonElement PreviewParameters()
    {
        var obj = new JsonObject();
        foreach (var parameter in _parameters)
        {
            if (_previewValues.TryGetValue(parameter.Name, out var text) && text.Length > 0)
                obj[parameter.Name] = text;
        }

        return JsonSerializer.SerializeToElement(obj);
    }

    private static DataSourceSettings HostSettings()
    {
        var host = DataSourceSettings.ForHost(maxRows: 20);
        return new DataSourceSettings
        {
            Configuration = host.Configuration,
            AllowedHosts = host.AllowedHosts,
            MaxRows = 20,
            CommandTimeout = TimeSpan.FromSeconds(15),
            HttpTimeout = TimeSpan.FromSeconds(15)
        };
    }

    private string Unique(string name)
    {
        var candidate = name;
        var suffix = 2;
        while (_sources.Any(source => source.Name == candidate))
        {
            candidate = name + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            suffix++;
        }

        return candidate;
    }

    private string UniqueParameter(string name)
    {
        var candidate = name;
        var suffix = 2;
        while (_parameters.Any(parameter => parameter.Name == candidate))
        {
            candidate = name + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            suffix++;
        }

        return candidate;
    }

    private static ReportParameter Clone(ReportParameter parameter) => new()
    {
        Name = parameter.Name,
        Kind = parameter.Kind,
        Default = parameter.Default,
        Required = parameter.Required
    };

    private static DataSource Clone(DataSource source) => new()
    {
        Name = source.Name,
        Kind = source.Kind,
        Connection = source.Connection,
        Provider = source.Provider,
        Command = source.Command,
        Url = source.Url,
        JsonPath = source.JsonPath,
        Headers = source.Headers?.Select(header => new DataSourceHeader { Name = header.Name, Secret = header.Secret }).ToList()
    };
}
