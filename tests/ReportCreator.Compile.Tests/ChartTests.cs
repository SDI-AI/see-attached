using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReportCreator.Compile;
using ReportCreator.Model;

namespace ReportCreator.Compile.Tests;

public class ChartTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void Bar_RendersGroupedBars()
    {
        var html = Compile(new ChartBlock
        {
            Id = "units",
            Kind = ChartKind.Bar,
            Title = "Units",
            WidthMm = 140,
            HeightMm = 80,
            ShowLegend = true,
            ShowGrid = true,
            Series =
            [
                new ChartSeries { Name = "Lamps", Color = "#1d4ed8" },
                new ChartSeries { Name = "Chairs", Color = "#0f766e" }
            ],
            Points =
            [
                new ChartPoint { Label = "Q1", Values = [10, 30] },
                new ChartPoint { Label = "Q2", Values = [20, 40] }
            ]
        });

        var svg = OneSvg(html);
        Assert.Contains("data-chart=\"bar\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("data-orientation", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("<?xml", svg, StringComparison.Ordinal);
        Assert.Contains("width=\"140mm\"", svg, StringComparison.Ordinal);
        Assert.Contains("height=\"80mm\"", svg, StringComparison.Ordinal);
        Assert.Contains(">Units</text>", svg, StringComparison.Ordinal);
        Assert.Contains(">Lamps</text>", svg, StringComparison.Ordinal);
        Assert.Contains("class=\"chart-grid\"", svg, StringComparison.Ordinal);
        var bars = Bars(svg);
        Assert.Equal(4, bars.Count);
        Assert.Contains(bars, bar => bar.Series == 0 && bar.Value == 10 && bar.Fill == "#1d4ed8");
        Assert.Contains(bars, bar => bar.Series == 1 && bar.Value == 40 && bar.Fill == "#0f766e");
        var low = bars.Single(bar => bar.Point == 0 && bar.Series == 0);
        var high = bars.Single(bar => bar.Point == 1 && bar.Series == 0);
        Assert.InRange(low.Height / high.Height, 0.4, 0.6);
    }

    [Fact]
    public void Bar_HorizontalGrowsAlongX()
    {
        var html = Compile(new ChartBlock
        {
            Id = "units",
            Kind = ChartKind.Bar,
            Horizontal = true,
            ShowLegend = false,
            WidthMm = 140,
            HeightMm = 50,
            Points =
            [
                new ChartPoint { Label = "North", Values = [10] },
                new ChartPoint { Label = "South", Values = [30] }
            ]
        });

        var svg = OneSvg(html);
        Assert.Contains("data-orientation=\"horizontal\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"chart-legend\"", svg, StringComparison.Ordinal);
        var bars = Bars(svg);
        Assert.Equal(2, bars.Count);
        Assert.True(bars[0].Y < bars[1].Y);
        Assert.InRange(bars[0].Width / bars[1].Width, 0.25, 0.42);
    }

    [Fact]
    public void Line_RendersAPointPerCategory()
    {
        var html = Compile(new ChartBlock
        {
            Id = "trend",
            Kind = ChartKind.Line,
            ShowLegend = false,
            Series = [new ChartSeries { Name = "Units", Color = "#c2410c" }],
            Points =
            [
                new ChartPoint { Label = "Jan", Values = [5] },
                new ChartPoint { Label = "Feb", Values = [20] },
                new ChartPoint { Label = "Mar", Values = [10] }
            ]
        });

        var svg = OneSvg(html);
        Assert.Contains("data-chart=\"line\"", svg, StringComparison.Ordinal);
        var line = Regex.Match(svg, "class=\"chart-line\"[^>]*stroke=\"#c2410c\"[^>]*points=\"([^\"]+)\"");
        Assert.True(line.Success);
        Assert.Equal(3, line.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        var points = Circles(svg);
        Assert.Equal(3, points.Count);
        Assert.True(points[1].Y < points[0].Y);
        Assert.True(points[1].Y < points[2].Y);
        Assert.DoesNotContain("<rect class=\"chart-bar\"", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Pie_RendersSlicesSizedByValue()
    {
        var html = Compile(new ChartBlock
        {
            Id = "mix",
            Kind = ChartKind.Pie,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
            Points =
            [
                new ChartPoint { Label = "Lamps", Values = [30] },
                new ChartPoint { Label = "Desks", Values = [10] }
            ]
        });

        var svg = OneSvg(html);
        Assert.Contains("data-chart=\"pie\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"chart-grid\"", svg, StringComparison.Ordinal);
        Assert.Contains(">Lamps</text>", svg, StringComparison.Ordinal);
        Assert.Contains(">Desks</text>", svg, StringComparison.Ordinal);
        Assert.Equal(1, LargeArc(svg, "30"));
        Assert.Equal(0, LargeArc(svg, "10"));
        Assert.Contains("fill=\"#1d4ed8\"", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#0f766e\"", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Binding_UsesThePathAndIgnoresLiteralPoints()
    {
        var html = Compile(
            new ChartBlock
            {
                Id = "units",
                Kind = ChartKind.Bar,
                DataPath = "quarters",
                CategoryPath = "name",
                ShowLegend = false,
                Series = [new ChartSeries { Name = "Lamps", Path = "lamps" }],
                Points = [new ChartPoint { Label = "LITERAL", Values = [1] }]
            },
            new { quarters = new[] { new { name = "Q1", lamps = 12 }, new { name = "Q2", lamps = 18 } } });

        var svg = OneSvg(html);
        Assert.Contains(">Q1</text>", svg, StringComparison.Ordinal);
        Assert.Contains(">Q2</text>", svg, StringComparison.Ordinal);
        Assert.Contains("data-value=\"12\"", svg, StringComparison.Ordinal);
        Assert.Contains("data-value=\"18\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("LITERAL", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Binding_ReadsAStringNumber()
    {
        var html = Compile(
            new ChartBlock
            {
                Id = "units",
                DataPath = "rows",
                CategoryPath = "name",
                ShowLegend = false,
                Series = [new ChartSeries { Name = "Amount", Path = "amount" }]
            },
            new { rows = new object[] { new { name = "North", amount = "12.5" }, new { name = "South", amount = 3 } } });

        var bars = Bars(OneSvg(html));
        Assert.Equal(12.5, bars.Single(bar => bar.Point == 0).Value);
        Assert.Equal(3, bars.Single(bar => bar.Point == 1).Value);
    }

    [Fact]
    public void Repeat_DrawsOneChartPerGroup()
    {
        var definition = new ReportDefinition
        {
            Body =
            {
                Blocks =
                [
                    new RepeatBlock
                    {
                        Id = "regions",
                        DataPath = "regions",
                        Blocks =
                        [
                            new TextBlock { Id = "name", Text = "{item.name}" },
                            new ChartBlock
                            {
                                Id = "month",
                                Kind = ChartKind.Bar,
                                DataPath = "item.months",
                                CategoryPath = "month",
                                ShowLegend = false,
                                WidthMm = 80,
                                HeightMm = 40,
                                Series = [new ChartSeries { Name = "Amount", Path = "amount" }]
                            }
                        ]
                    }
                ]
            }
        };
        var data = JsonSerializer.SerializeToElement(new
        {
            regions = new object[]
            {
                new { name = "Amber Reach", months = new[] { new { month = "Jan", amount = 10 }, new { month = "Feb", amount = 30 } } },
                new { name = "Blue Harbor", months = new[] { new { month = "Jan", amount = 5 }, new { month = "Feb", amount = 7 } } }
            }
        });
        var html = ReportCompiler.Compile(definition, data);
        var svgs = Svgs(html);

        Assert.Equal(2, svgs.Count);
        Assert.Contains("Amber Reach", html, StringComparison.Ordinal);
        Assert.Contains("Blue Harbor", html, StringComparison.Ordinal);
        Assert.Contains("data-value=\"30\"", svgs[0], StringComparison.Ordinal);
        Assert.Contains("data-value=\"5\"", svgs[1], StringComparison.Ordinal);
        Assert.DoesNotContain("data-value=\"30\"", svgs[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Options_ApplySizeTitleLegendColorGridFormatAndFont()
    {
        var html = Compile(new ChartBlock
        {
            Id = "units",
            Title = "Sample quarters",
            WidthMm = 100,
            HeightMm = 55,
            ShowLegend = false,
            ShowGrid = false,
            ShowValues = true,
            Format = "N0",
            XAxis = "Quarter",
            YAxis = "Units",
            Style = new BoxStyle
            {
                FontFamily = "Georgia",
                FontSizePt = 12,
                Bold = true,
                Italic = true,
                Color = "#111827"
            },
            Series = [new ChartSeries { Name = "Hidden", Color = "#c2410c" }],
            Points = [new ChartPoint { Label = "Q1", Values = [1200] }]
        }, culture: Us);

        var svg = OneSvg(html);
        Assert.Contains("width=\"100mm\"", svg, StringComparison.Ordinal);
        Assert.Contains("height=\"55mm\"", svg, StringComparison.Ordinal);
        Assert.Contains("class=\"chart-title\"", svg, StringComparison.Ordinal);
        Assert.Contains(">Sample quarters</text>", svg, StringComparison.Ordinal);
        Assert.Contains(">Quarter</text>", svg, StringComparison.Ordinal);
        Assert.Contains(">Units</text>", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"chart-legend\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"chart-grid\"", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#c2410c\"", svg, StringComparison.Ordinal);
        Assert.Contains("font-family=\"Georgia, &quot;Source Sans 3&quot;, serif\"", svg, StringComparison.Ordinal);
        Assert.Contains("font-size=\"4.233\"", svg, StringComparison.Ordinal);
        Assert.Contains("font-weight=\"700\"", svg, StringComparison.Ordinal);
        Assert.Contains("font-style=\"italic\"", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#111827\"", svg, StringComparison.Ordinal);
        Assert.Matches("class=\"chart-value\"[^>]*>1,200</text>", svg);
    }

    [Fact]
    public void AxisOverride_ChangesTheScale()
    {
        var open = Bars(OneSvg(Compile(ScaleChart(null, null))));
        var capped = Bars(OneSvg(Compile(ScaleChart(0, 40))));
        var openBar = open.Single(bar => bar.Value == 20);
        var cappedBar = capped.Single(bar => bar.Value == 20);
        Assert.InRange(cappedBar.Height / openBar.Height, 0.4, 0.6);
    }

    [Fact]
    public void AxisOverride_IgnoresAMinimumThatIsNotBelowTheMaximum()
    {
        var warnings = new List<string>();
        var html = Compile(ScaleChart(50, 10), warnings: warnings);
        var bars = Bars(OneSvg(html));
        var low = bars.Single(bar => bar.Value == 10);
        var high = bars.Single(bar => bar.Value == 20);
        Assert.InRange(low.Height / high.Height, 0.4, 0.6);
        Assert.Contains("Chart 'scale' ignored a minimum that is not below the maximum.", warnings);
        Assert.Contains("data-warning=\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "has no data")]
    [InlineData(false, "has no numeric values")]
    public void InvalidData_DrawsAPlaceholderAndWarns(bool empty, string reason)
    {
        var warnings = new List<string>();
        var chart = new ChartBlock
        {
            Id = "units",
            WidthMm = 90,
            HeightMm = 40,
            Points = empty ? [] : [new ChartPoint { Label = "Q1", Values = [] }]
        };
        var html = Compile(chart, warnings: warnings);

        Assert.Contains("chart-empty", html, StringComparison.Ordinal);
        Assert.Contains(">Invalid chart</span>", html, StringComparison.Ordinal);
        Assert.Contains("data-warning=\"", html, StringComparison.Ordinal);
        Assert.Contains(reason, html, StringComparison.Ordinal);
        Assert.Contains("width:90mm", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<svg", html, StringComparison.Ordinal);
        Assert.Contains(warnings, warning => warning.Contains(reason, StringComparison.Ordinal));
        Assert.Contains("Chart 'units' " + reason + ".", warnings);
    }

    [Fact]
    public void EmptyBoundValue_DrawsAPlaceholderWithoutUsingTheLiteral()
    {
        var warnings = new List<string>();
        var html = Compile(
            new ChartBlock
            {
                Id = "units",
                DataPath = "quarters",
                CategoryPath = "name",
                Series = [new ChartSeries { Name = "Lamps", Path = "lamps" }],
                Points = [new ChartPoint { Label = "LITERAL", Values = [9] }]
            },
            new { quarters = Array.Empty<object>() },
            warnings);

        Assert.Contains("chart-empty", html, StringComparison.Ordinal);
        Assert.Contains("Chart 'units' has no data.", warnings);
        Assert.DoesNotContain("LITERAL", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<svg", html, StringComparison.Ordinal);

        var missing = Compile(
            new ChartBlock
            {
                Id = "units",
                DataPath = "missing.rows",
                Series = [new ChartSeries { Path = "amount" }]
            },
            new { });
        Assert.Contains("Invalid chart", missing, StringComparison.Ordinal);

        var text = Compile(
            new ChartBlock
            {
                Id = "units",
                DataPath = "rows",
                CategoryPath = "name",
                Series = [new ChartSeries { Name = "Amount", Path = "amount" }]
            },
            new { rows = new[] { new { name = "North", amount = "n/a" } } },
            warnings);
        Assert.Contains("has no numeric values", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Pie_DropsNonPositiveValues()
    {
        var warnings = new List<string>();
        var mixed = Compile(new ChartBlock
        {
            Id = "mix",
            Kind = ChartKind.Pie,
            ShowLegend = true,
            Points =
            [
                new ChartPoint { Label = "Lamps", Values = [12] },
                new ChartPoint { Label = "None", Values = [0] },
                new ChartPoint { Label = "Loss", Values = [-4] }
            ]
        }, warnings: warnings);

        var svg = OneSvg(mixed);
        Assert.Contains("data-value=\"12\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain(">None</text>", svg, StringComparison.Ordinal);
        Assert.DoesNotContain(">Loss</text>", svg, StringComparison.Ordinal);
        Assert.Contains("Chart 'mix' left out pie values that are not positive.", warnings);

        warnings.Clear();
        var empty = Compile(new ChartBlock
        {
            Id = "mix",
            Kind = ChartKind.Pie,
            Points =
            [
                new ChartPoint { Label = "None", Values = [0] },
                new ChartPoint { Label = "Loss", Values = [-4] }
            ]
        }, warnings: warnings);
        Assert.Contains("chart-empty", empty, StringComparison.Ordinal);
        Assert.Contains("Chart 'mix' has no positive values.", warnings);
        Assert.DoesNotContain("<svg", empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Truncation_WarnsAndKeepsTheCap()
    {
        var warnings = new List<string>();
        var points = new List<ChartPoint>();
        for (var index = 0; index < ChartBlock.MaxPoints + 4; index++)
            points.Add(new ChartPoint { Label = "P" + index.ToString(CultureInfo.InvariantCulture), Values = [index + 1] });
        var wide = new ChartBlock
        {
            Id = "wide",
            ShowLegend = false,
            Points = points
        };
        for (var index = 0; index < ChartBlock.MaxSeries + 2; index++)
            wide.Points[0].Values.Add(index + 1);

        var html = Compile(wide, warnings: warnings);
        var svg = OneSvg(html);
        Assert.Equal(ChartBlock.MaxPoints, Regex.Matches(svg, "class=\"chart-category\"").Count);
        Assert.Equal(ChartBlock.MaxPoints * ChartBlock.MaxSeries, Bars(svg).Count);
        Assert.Contains("Chart 'wide' kept the first " + ChartBlock.MaxPoints.ToString(CultureInfo.InvariantCulture) + " points.", warnings);
        Assert.Contains("Chart 'wide' kept the first " + ChartBlock.MaxSeries.ToString(CultureInfo.InvariantCulture) + " series.", warnings);
        Assert.Contains("data-warning=\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Value_IsHtmlEncoded()
    {
        var html = Compile(new ChartBlock
        {
            Id = "units",
            Title = "A<B&C",
            ShowLegend = false,
            Points = [new ChartPoint { Label = "A<B&C", Values = [4] }]
        });

        Assert.Contains(">A&lt;B&amp;C</text>", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Bar chart A&lt;B&amp;C\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("A<B", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Validator_RejectsABadChartAndAllowsEmptyData()
    {
        var broken = new ReportDefinition
        {
            Body =
            {
                Blocks =
                [
                    new ChartBlock
                    {
                        Id = "units",
                        Kind = (ChartKind)99,
                        LegendPosition = (ChartLegendPosition)99,
                        DataPath = "not a path",
                        CategoryPath = "also bad",
                        Title = new string('T', 121),
                        XAxis = new string('X', 81),
                        Format = "Q",
                        WidthMm = 0,
                        Series = [new ChartSeries { Name = new string('N', 81), Path = "bad path", Color = "blue" }]
                    }
                ]
            }
        };
        var errors = ReportValidator.Validate(broken);
        Assert.Contains(errors, error => error.Contains("chart type", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("legend position", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("binding path", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("category path", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("title", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("axis label", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("format", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("width", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("series name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("series path", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("series color", StringComparison.OrdinalIgnoreCase));

        var empty = new ReportDefinition
        {
            Body = { Blocks = [new ChartBlock { Id = "units" }] }
        };
        Assert.Empty(ReportValidator.Validate(empty));
        Assert.Contains("Invalid chart", ReportCompiler.Compile(empty, JsonSerializer.SerializeToElement(new { })), StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_BumpsTo7WhenAChartIsSavedAndLeavesOlderFilesAlone()
    {
        var definition = new ReportDefinition
        {
            SchemaVersion = 2,
            Name = "Summary",
            Body = { Blocks = [new ChartBlock { Id = "units", Points = [new ChartPoint { Label = "Q1", Values = [1] }] }] }
        };
        var json = ReportJson.Write(definition);
        var again = ReportJson.Read(json);

        Assert.Equal(7, definition.SchemaVersion);
        Assert.Equal(7, again.SchemaVersion);
        var chart = Assert.IsType<ChartBlock>(again.Body.Blocks[0]);
        Assert.Equal(ChartKind.Bar, chart.Kind);
        Assert.Equal("Q1", chart.Points[0].Label);

        var barcodeOnly = new ReportDefinition
        {
            SchemaVersion = 2,
            Body = { Blocks = [new BarcodeBlock { Id = "code", Value = "SAMPLE-001" }] }
        };
        ReportJson.Write(barcodeOnly);
        Assert.Equal(6, barcodeOnly.SchemaVersion);

        var nested = new ReportDefinition
        {
            SchemaVersion = 1,
            Body =
            {
                Blocks =
                [
                    new RepeatBlock
                    {
                        Id = "regions",
                        DataPath = "regions",
                        Blocks = [new ChartBlock { Id = "units", Points = [new ChartPoint { Label = "Q1", Values = [1] }] }]
                    }
                ]
            }
        };
        ReportJson.Write(nested);
        Assert.Equal(7, nested.SchemaVersion);

        foreach (var sample in new[] { ("invoice", 1), ("orders", 4), ("watermark", 5), ("barcode", 6) })
        {
            var root = Path.Combine(AppContext.BaseDirectory, "fixtures", sample.Item1);
            var report = ReportJson.Read(File.ReadAllText(Path.Combine(root, "definition.json")));
            Assert.Equal(sample.Item2, report.SchemaVersion);
            Assert.Empty(ReportValidator.Validate(report));
            ReportJson.Write(report);
            Assert.Equal(sample.Item2, report.SchemaVersion);
        }
    }

    [Fact]
    public void Json_RoundTripsTheOptionSet()
    {
        const string json = """
            {
              "schemaVersion": 7,
              "name": "Summary",
              "body": {
                "blocks": [
                  {
                    "type": "chart",
                    "id": "units",
                    "kind": "line",
                    "horizontal": true,
                    "dataPath": "quarters",
                    "categoryPath": "name",
                    "title": "Units by quarter",
                    "showLegend": false,
                    "legendPosition": "right",
                    "xAxis": "Quarter",
                    "yAxis": "Units",
                    "showGrid": false,
                    "showValues": true,
                    "format": "0",
                    "minimum": 0,
                    "maximum": 200,
                    "widthMm": 120,
                    "heightMm": 60,
                    "series": [
                      { "name": "Lamps", "path": "lamps", "color": "#1d4ed8" }
                    ],
                    "points": [
                      { "label": "Fallback", "values": [1, 2] }
                    ]
                  }
                ]
              }
            }
            """;

        var definition = ReportJson.Read(json);
        var chart = Assert.IsType<ChartBlock>(definition.Body.Blocks[0]);
        Assert.Equal(ChartKind.Line, chart.Kind);
        Assert.True(chart.Horizontal);
        Assert.Equal("quarters", chart.DataPath);
        Assert.Equal("name", chart.CategoryPath);
        Assert.False(chart.ShowLegend);
        Assert.Equal(ChartLegendPosition.Right, chart.LegendPosition);
        Assert.False(chart.ShowGrid);
        Assert.True(chart.ShowValues);
        Assert.Equal("0", chart.Format);
        Assert.Equal(0m, chart.Minimum);
        Assert.Equal(200m, chart.Maximum);
        Assert.Equal(120m, chart.WidthMm);
        Assert.Equal("#1d4ed8", chart.Series[0].Color);
        Assert.Equal(2, chart.Points[0].Values.Count);

        var saved = ReportJson.Read(ReportJson.Write(definition));
        var again = Assert.IsType<ChartBlock>(saved.Body.Blocks[0]);
        Assert.Equal(ChartKind.Line, again.Kind);
        Assert.Equal(ChartLegendPosition.Right, again.LegendPosition);
        Assert.Equal("Lamps", again.Series[0].Name);
        Assert.Equal(1m, again.Points[0].Values[0]);
        Assert.Equal(7, saved.SchemaVersion);
    }

    [Fact]
    public void Sample_OpensTheSalesSummary()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "sales-summary");
        var definition = ReportJson.Read(File.ReadAllText(Path.Combine(root, "definition.json")));
        var data = ReportJson.ReadData(File.ReadAllText(Path.Combine(root, "data.json")));
        Assert.Equal(7, definition.SchemaVersion);
        Assert.Empty(ReportValidator.Validate(definition));

        var warnings = new List<string>();
        var html = ReportCompiler.Compile(definition, data, new CompileOptions { Culture = Us, Warnings = warnings });
        var again = ReportJson.Read(ReportJson.Write(definition));

        Assert.Equal(7, again.SchemaVersion);
        Assert.Empty(warnings);
        Assert.Contains("Fictional Supply", html, StringComparison.Ordinal);
        Assert.Contains("Amber Reach", html, StringComparison.Ordinal);
        Assert.Contains("Blue Harbor", html, StringComparison.Ordinal);
        Assert.Contains("Cedar Mesa", html, StringComparison.Ordinal);
        Assert.Contains(">Q1</text>", html, StringComparison.Ordinal);
        Assert.Contains(">Lamps</text>", html, StringComparison.Ordinal);
        Assert.Contains("data-chart=\"bar\"", html, StringComparison.Ordinal);
        Assert.Contains("data-chart=\"line\"", html, StringComparison.Ordinal);
        Assert.Contains("data-chart=\"pie\"", html, StringComparison.Ordinal);
        Assert.Contains("data-orientation=\"horizontal\"", html, StringComparison.Ordinal);
        Assert.Equal(6, Svgs(html).Count);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
        Assert.Contains(ReportBindings.List(definition), binding => binding.Path == "quarters" && binding.Kind == ReportBindingKind.Table);
        Assert.Contains(ReportBindings.List(definition), binding => binding.Path == "lamps" && binding.TablePath == "quarters");
        Assert.Contains(ReportBindings.List(definition), binding => binding.Path == "amount" && binding.TablePath == "regions.months");
    }

    private static ChartBlock ScaleChart(decimal? minimum, decimal? maximum) => new()
    {
        Id = "scale",
        ShowLegend = false,
        ShowGrid = false,
        Minimum = minimum,
        Maximum = maximum,
        WidthMm = 120,
        HeightMm = 70,
        Points =
        [
            new ChartPoint { Label = "Low", Values = [10] },
            new ChartPoint { Label = "High", Values = [20] }
        ]
    };

    private static string Compile(ChartBlock chart, object? data = null, ICollection<string>? warnings = null, CultureInfo? culture = null)
    {
        var definition = new ReportDefinition
        {
            Body = { Blocks = [chart] }
        };
        return ReportCompiler.Compile(definition, JsonSerializer.SerializeToElement(data ?? new { }), new CompileOptions
        {
            Culture = culture ?? CultureInfo.InvariantCulture,
            Warnings = warnings
        });
    }

    private static string OneSvg(string html)
    {
        var svgs = Svgs(html);
        Assert.Single(svgs);
        return svgs[0];
    }

    private static List<string> Svgs(string html)
    {
        var found = new List<string>();
        var index = 0;
        while (true)
        {
            var start = html.IndexOf("<svg ", index, StringComparison.Ordinal);
            if (start < 0)
                break;
            var end = html.IndexOf("</svg>", start, StringComparison.Ordinal);
            Assert.True(end > start);
            found.Add(html[start..(end + "</svg>".Length)]);
            index = end + "</svg>".Length;
        }

        return found;
    }

    private readonly record struct BarMark(int Point, int Series, double Value, double X, double Y, double Width, double Height, string Fill);

    private static List<BarMark> Bars(string svg)
    {
        var found = new List<BarMark>();
        foreach (Match match in Regex.Matches(svg, "<rect class=\"chart-bar\" data-point=\"(\\d+)\" data-series=\"(\\d+)\" data-value=\"([^\"]+)\" x=\"([^\"]+)\" y=\"([^\"]+)\" width=\"([^\"]+)\" height=\"([^\"]+)\" fill=\"([^\"]+)\"/>"))
        {
            found.Add(new BarMark(
                int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[6].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[7].Value, CultureInfo.InvariantCulture),
                match.Groups[8].Value));
        }

        return found;
    }

    private readonly record struct CircleMark(int Point, double X, double Y);

    private static List<CircleMark> Circles(string svg)
    {
        var found = new List<CircleMark>();
        foreach (Match match in Regex.Matches(svg, "<circle class=\"chart-point\"[^>]*data-point=\"(\\d+)\"[^>]*cx=\"([^\"]+)\" cy=\"([^\"]+)\""))
        {
            found.Add(new CircleMark(
                int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)));
        }

        return found.OrderBy(mark => mark.Point).ToList();
    }

    private static int LargeArc(string svg, string value)
    {
        var match = Regex.Match(svg, "data-value=\"" + value + "\"[^>]*d=\"[^\"]*A [0-9.]+ [0-9.]+ 0 ([01]) 1");
        Assert.True(match.Success, "No pie slice for " + value + ".");
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
}
