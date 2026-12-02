using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReportCreator.Compile;
using ReportCreator.Model;
using ReportCreator.Pdf;

namespace ReportCreator.Pdf.Tests;

public partial class PdfExportTests
{
    [Fact]
    public async Task Export_PrintsTheChartSvg()
    {
        var definition = new ReportDefinition
        {
            Name = "Sales summary",
            Page = new PageSetup
            {
                Margin = new Margin { Top = 12, Right = 12, Bottom = 12, Left = 12 }
            },
            Body =
            {
                Blocks =
                [
                    new TextBlock { Id = "title", Text = "Sample quarters" },
                    new ChartBlock
                    {
                        Id = "units",
                        Kind = ChartKind.Bar,
                        Title = "Units by quarter",
                        ShowValues = true,
                        Format = "0",
                        WidthMm = 140,
                        HeightMm = 70,
                        Series = [new ChartSeries { Name = "Lamps", Color = "#1d4ed8" }],
                        Points =
                        [
                            new ChartPoint { Label = "Q1", Values = [120] },
                            new ChartPoint { Label = "Q2", Values = [180] }
                        ]
                    },
                    new ChartBlock
                    {
                        Id = "mix",
                        Kind = ChartKind.Pie,
                        Title = "Product mix",
                        WidthMm = 90,
                        HeightMm = 70,
                        Points =
                        [
                            new ChartPoint { Label = "Lamps", Values = [30] },
                            new ChartPoint { Label = "Desks", Values = [10] }
                        ]
                    }
                ]
            }
        };
        var data = JsonSerializer.SerializeToElement(new { });
        var html = ReportCompiler.Compile(definition, data, new CompileOptions
        {
            Culture = CultureInfo.GetCultureInfo("en-US")
        });
        Assert.Contains("<svg ", html, StringComparison.Ordinal);
        Assert.Contains("data-chart=\"bar\"", html, StringComparison.Ordinal);
        Assert.Contains("data-chart=\"pie\"", html, StringComparison.Ordinal);
        Assert.Contains("width=\"140mm\"", html, StringComparison.Ordinal);
        Assert.Contains("fill=\"#1d4ed8\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<?xml", html, StringComparison.Ordinal);

        await using var exporter = await ReportPdfExporter.LaunchAsync(new PdfExportOptions
        {
            Culture = CultureInfo.GetCultureInfo("en-US")
        });
        var pdf = await exporter.ExportAsync(definition, data, TestContext.Current.CancellationToken);

        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf[..5]), StringComparison.Ordinal);
        var text = ExtractText(pdf);
        Assert.Contains("Sample quarters", text, StringComparison.Ordinal);
        Assert.Contains("Units by quarter", text, StringComparison.Ordinal);
        Assert.Contains("Q1", text, StringComparison.Ordinal);
        Assert.Contains("Lamps", text, StringComparison.Ordinal);
        var streams = ContentStreams(pdf);
        var rectangles = Regex.Matches(streams, @"\bre\b").Count;
        var curves = Regex.Matches(streams, @"\bc\b").Count;
        Assert.True(rectangles > 8, "Expected the bar chart SVG to paint as PDF rectangles, got " + rectangles + ".");
        Assert.True(curves > 4, "Expected the pie chart SVG to paint as PDF curves, got " + curves + ".");
    }
}
