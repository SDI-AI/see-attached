using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ReportCreator.Model;

namespace ReportCreator.Compile;

internal readonly record struct ChartDrawing(bool Ok, string Svg, string? Problem, IReadOnlyList<string> Notes)
{
    public static ChartDrawing Invalid(string problem, IReadOnlyList<string>? notes = null) =>
        new(false, "", problem, notes ?? []);

    public static ChartDrawing Ready(string svg, IReadOnlyList<string> notes) =>
        new(true, svg, null, notes);
}

// The compiler draws the chart. There is no script and no chart library, so the
// PDF prints the same SVG the browser shows.
internal static class ChartSvg
{
    private static readonly string[] Palette =
    [
        "#1d4ed8",
        "#0f766e",
        "#c2410c",
        "#7c3aed",
        "#b45309",
        "#be123c",
        "#0369a1",
        "#4d7c0f"
    ];

    public static decimal Width(ChartBlock chart) => chart.WidthMm is > 0 and <= 2000 ? chart.WidthMm.Value : 140m;

    public static decimal Height(ChartBlock chart) => chart.HeightMm is > 0 and <= 2000 ? chart.HeightMm.Value : 80m;

    public static ChartDrawing Draw(ChartBlock chart, DataScope scope, CompileOptions options)
    {
        try
        {
            if (!Enum.IsDefined(chart.Kind))
                return ChartDrawing.Invalid("could not be drawn");

            var data = Prepare(chart, scope, options);
            if (data.Problem is not null)
                return ChartDrawing.Invalid(data.Problem, data.Notes);

            var frame = Layout(chart, data);
            var svg = chart.Kind == ChartKind.Pie
                ? DrawPie(chart, data, frame, options.Culture)
                : DrawCartesian(chart, data, frame, options.Culture);
            return ChartDrawing.Ready(svg, data.Notes);
        }
        catch (Exception)
        {
            // A bad number or an overflow is a blank chart, not a failed compile.
            return ChartDrawing.Invalid("could not be drawn");
        }
    }

    private static PlotData Prepare(ChartBlock chart, DataScope scope, CompileOptions options)
    {
        var data = new PlotData();
        var pie = chart.Kind == ChartKind.Pie;
        if (!string.IsNullOrWhiteSpace(chart.DataPath))
            ReadBound(chart, scope, options, data, pie);
        else
            ReadLiteral(chart, data, pie);

        if (data.Problem is not null || !pie)
            return data;

        var keptLabels = new List<string>();
        var keptSeries = new List<SeriesPaint>();
        var kept = new List<decimal>();
        var dropped = false;
        for (var index = 0; index < data.Labels.Count; index++)
        {
            var value = data.Values[index, 0];
            if (value <= 0)
            {
                dropped = true;
                continue;
            }

            kept.Add(value);
            keptLabels.Add(data.Labels[index]);
            keptSeries.Add(new SeriesPaint(data.Labels[index], Palette[(kept.Count - 1) % Palette.Length]));
        }

        if (kept.Count == 0)
        {
            data.Problem = "has no positive values";
            return data;
        }

        if (dropped)
            data.Notes.Add("left out pie values that are not positive");

        data.Labels = keptLabels;
        data.Series = keptSeries;
        data.Values = new decimal[kept.Count, 1];
        for (var index = 0; index < kept.Count; index++)
            data.Values[index, 0] = kept[index];
        return data;
    }

    private static void ReadBound(ChartBlock chart, DataScope scope, CompileOptions options, PlotData data, bool pie)
    {
        var rows = Rows(scope, chart.DataPath!);
        if (rows.Count == 0)
        {
            data.Problem = "has no data";
            return;
        }

        if (rows.Count > ChartBlock.MaxPoints)
        {
            data.Notes.Add("kept the first " + ChartBlock.MaxPoints.ToString(CultureInfo.InvariantCulture) + " points");
            rows = rows.Take(ChartBlock.MaxPoints).ToList();
        }

        var series = (chart.Series ?? []).Where(item => !string.IsNullOrWhiteSpace(item.Path)).ToList();
        if (series.Count == 0)
        {
            data.Problem = "has no numeric values";
            return;
        }

        if (pie && series.Count > 1)
        {
            data.Notes.Add("uses the first series for a pie");
            series = series.Take(1).ToList();
        }
        else if (!pie && series.Count > ChartBlock.MaxSeries)
        {
            data.Notes.Add("kept the first " + ChartBlock.MaxSeries.ToString(CultureInfo.InvariantCulture) + " series");
            series = series.Take(ChartBlock.MaxSeries).ToList();
        }

        var any = false;
        var values = new decimal[rows.Count, series.Count];
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            data.Labels.Add(LabelOf(scope, rows[rowIndex], chart.CategoryPath, options.Culture));
            for (var seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
            {
                var number = ValueOf(scope, rows[rowIndex], series[seriesIndex].Path);
                if (number is null)
                    continue;
                any = true;
                values[rowIndex, seriesIndex] = number.Value;
            }
        }

        if (!any)
        {
            data.Problem = "has no numeric values";
            return;
        }

        for (var index = 0; index < series.Count; index++)
        {
            var name = string.IsNullOrWhiteSpace(series[index].Name) ? "Series " + (index + 1).ToString(CultureInfo.InvariantCulture) : series[index].Name;
            data.Series.Add(new SeriesPaint(name, ColorFor(series[index].Color, index)));
        }

        data.Values = values;
    }

    private static void ReadLiteral(ChartBlock chart, PlotData data, bool pie)
    {
        var points = (chart.Points ?? []).ToList();
        if (points.Count == 0)
        {
            data.Problem = "has no data";
            return;
        }

        if (points.Count > ChartBlock.MaxPoints)
        {
            data.Notes.Add("kept the first " + ChartBlock.MaxPoints.ToString(CultureInfo.InvariantCulture) + " points");
            points = points.Take(ChartBlock.MaxPoints).ToList();
        }

        var width = 0;
        foreach (var point in points)
            width = Math.Max(width, point.Values?.Count ?? 0);
        if (width == 0)
        {
            data.Problem = "has no numeric values";
            return;
        }

        var defined = chart.Series ?? [];
        if (pie)
        {
            if (defined.Count > 1)
                data.Notes.Add("uses the first series for a pie");
            width = 1;
        }
        else if (width > ChartBlock.MaxSeries)
        {
            data.Notes.Add("kept the first " + ChartBlock.MaxSeries.ToString(CultureInfo.InvariantCulture) + " series");
            width = ChartBlock.MaxSeries;
        }

        var values = new decimal[points.Count, width];
        for (var pointIndex = 0; pointIndex < points.Count; pointIndex++)
        {
            var point = points[pointIndex];
            data.Labels.Add(string.IsNullOrWhiteSpace(point.Label) ? "(blank)" : point.Label);
            for (var seriesIndex = 0; seriesIndex < width; seriesIndex++)
            {
                if (point.Values is { } cells && seriesIndex < cells.Count)
                    values[pointIndex, seriesIndex] = cells[seriesIndex];
            }
        }

        for (var index = 0; index < width; index++)
        {
            var spec = index < defined.Count ? defined[index] : null;
            var name = string.IsNullOrWhiteSpace(spec?.Name) ? "Series " + (index + 1).ToString(CultureInfo.InvariantCulture) : spec!.Name;
            data.Series.Add(new SeriesPaint(name, ColorFor(spec?.Color, index)));
        }

        data.Values = values;
    }

    private static string DrawCartesian(ChartBlock chart, PlotData data, Frame frame, CultureInfo culture)
    {
        var horizontal = chart.Kind == ChartKind.Bar && chart.Horizontal;
        var values = new List<decimal>();
        for (var point = 0; point < data.Labels.Count; point++)
        {
            for (var series = 0; series < data.Series.Count; series++)
                values.Add(data.Values[point, series]);
        }

        var (min, max, ignored) = Axis(values, chart.Minimum, chart.Maximum);
        if (ignored)
            data.Notes.Add("ignored a minimum that is not below the maximum");

        var svg = Start(chart, frame);
        svg.Append("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
        Title(svg, chart, frame);
        var plot = frame.Plot;
        if (chart.ShowGrid && chart.Kind != ChartKind.Pie)
        {
            foreach (var tick in Ticks(min, max))
            {
                if (horizontal)
                {
                    var x = plot.X + Span(tick, min, max) * plot.W;
                    Line(svg, "chart-grid", x, plot.Y, x, plot.Y + plot.H, "#e5e7eb", 0.25);
                }
                else
                {
                    var y = plot.Y + (1 - Span(tick, min, max)) * plot.H;
                    Line(svg, "chart-grid", plot.X, y, plot.X + plot.W, y, "#e5e7eb", 0.25);
                }
            }
        }

        if (min < 0 && max > 0)
        {
            if (horizontal)
            {
                var x = plot.X + Span(0, min, max) * plot.W;
                Line(svg, "chart-zero", x, plot.Y, x, plot.Y + plot.H, "#6b7280", 0.3);
            }
            else
            {
                var y = plot.Y + (1 - Span(0, min, max)) * plot.H;
                Line(svg, "chart-zero", plot.X, y, plot.X + plot.W, y, "#6b7280", 0.3);
            }
        }

        svg.Append("<rect class=\"chart-frame\" x=\"").Append(Num(plot.X))
            .Append("\" y=\"").Append(Num(plot.Y))
            .Append("\" width=\"").Append(Num(plot.W))
            .Append("\" height=\"").Append(Num(plot.H))
            .Append("\" fill=\"none\" stroke=\"#d1d5db\" stroke-width=\"0.25\"/>");

        if (chart.Kind == ChartKind.Line)
            DrawLines(svg, chart, data, frame, culture, min, max);
        else if (horizontal)
            DrawHorizontalBars(svg, chart, data, frame, culture, min, max);
        else
            DrawVerticalBars(svg, chart, data, frame, culture, min, max);

        if (horizontal)
            CategoryLabelsLeft(svg, data, frame);
        else
            CategoryLabelsBottom(svg, data, frame);

        TickLabels(svg, chart, frame, culture, min, max, horizontal);
        AxisTitles(svg, chart, frame, horizontal);
        Legend(svg, data, frame);
        svg.Append("</svg>");
        return svg.ToString();
    }

    private static void DrawVerticalBars(StringBuilder svg, ChartBlock chart, PlotData data, Frame frame, CultureInfo culture, decimal min, decimal max)
    {
        var plot = frame.Plot;
        var points = data.Labels.Count;
        var seriesCount = data.Series.Count;
        var slot = plot.W / points;
        var inner = slot * 0.72;
        var bar = inner / seriesCount;
        var zero = plot.Y + (1 - Span(0, min, max)) * plot.H;
        for (var point = 0; point < points; point++)
        {
            for (var series = 0; series < seriesCount; series++)
            {
                var value = data.Values[point, series];
                var yValue = plot.Y + (1 - Span(value, min, max)) * plot.H;
                var top = Math.Min(zero, yValue);
                var height = Math.Max(0.2, Math.Abs(yValue - zero));
                if (value == 0)
                    height = 0.2;
                var x = plot.X + point * slot + (slot - inner) / 2 + series * bar;
                Bar(svg, point, series, value, x, top, Math.Max(0.3, bar * 0.9), height, data.Series[series].Color);
                if (chart.ShowValues)
                {
                    var labelY = value >= 0 ? top - frame.Font * 0.35 : top + height + frame.Font * 0.9;
                    Text(svg, "chart-value", Format(value, chart.Format, culture), x + bar * 0.45, Math.Clamp(labelY, frame.Font, frame.Height - 1), "middle", null);
                }
            }
        }
    }

    private static void DrawHorizontalBars(StringBuilder svg, ChartBlock chart, PlotData data, Frame frame, CultureInfo culture, decimal min, decimal max)
    {
        var plot = frame.Plot;
        var points = data.Labels.Count;
        var seriesCount = data.Series.Count;
        var slot = plot.H / points;
        var inner = slot * 0.72;
        var bar = inner / seriesCount;
        var zero = plot.X + Span(0, min, max) * plot.W;
        for (var point = 0; point < points; point++)
        {
            for (var series = 0; series < seriesCount; series++)
            {
                var value = data.Values[point, series];
                var xValue = plot.X + Span(value, min, max) * plot.W;
                var left = Math.Min(zero, xValue);
                var width = Math.Max(0.2, Math.Abs(xValue - zero));
                if (value == 0)
                    width = 0.2;
                var y = plot.Y + point * slot + (slot - inner) / 2 + series * bar;
                Bar(svg, point, series, value, left, y, width, Math.Max(0.3, bar * 0.9), data.Series[series].Color);
                if (chart.ShowValues)
                {
                    var labelX = value >= 0 ? left + width + 1 : left - 1;
                    var anchor = value >= 0 ? "start" : "end";
                    Text(svg, "chart-value", Format(value, chart.Format, culture), Math.Clamp(labelX, 1, frame.Width - 1), y + bar * 0.45, anchor, "central");
                }
            }
        }
    }

    private static void DrawLines(StringBuilder svg, ChartBlock chart, PlotData data, Frame frame, CultureInfo culture, decimal min, decimal max)
    {
        var plot = frame.Plot;
        var points = data.Labels.Count;
        var slot = plot.W / points;
        for (var series = 0; series < data.Series.Count; series++)
        {
            var color = data.Series[series].Color;
            svg.Append("<polyline class=\"chart-line\" data-series=\"").Append(series.ToString(CultureInfo.InvariantCulture))
                .Append("\" fill=\"none\" stroke=\"").Append(color)
                .Append("\" stroke-width=\"0.6\" stroke-linejoin=\"round\" stroke-linecap=\"round\" points=\"");
            for (var point = 0; point < points; point++)
            {
                var x = plot.X + slot * (point + 0.5);
                var y = plot.Y + (1 - Span(data.Values[point, series], min, max)) * plot.H;
                if (point > 0)
                    svg.Append(' ');
                svg.Append(Num(x)).Append(',').Append(Num(y));
            }

            svg.Append("\"/>");
            for (var point = 0; point < points; point++)
            {
                var value = data.Values[point, series];
                var x = plot.X + slot * (point + 0.5);
                var y = plot.Y + (1 - Span(value, min, max)) * plot.H;
                svg.Append("<circle class=\"chart-point\" data-series=\"").Append(series.ToString(CultureInfo.InvariantCulture))
                    .Append("\" data-point=\"").Append(point.ToString(CultureInfo.InvariantCulture))
                    .Append("\" data-value=\"").Append(Raw(value))
                    .Append("\" cx=\"").Append(Num(x))
                    .Append("\" cy=\"").Append(Num(y))
                    .Append("\" r=\"1.1\" fill=\"").Append(color).Append("\"/>");
                if (chart.ShowValues)
                    Text(svg, "chart-value", Format(value, chart.Format, culture), x, Math.Clamp(y - frame.Font * 0.7, frame.Font, frame.Height - 1), "middle", null);
            }
        }
    }

    private static string DrawPie(ChartBlock chart, PlotData data, Frame frame, CultureInfo culture)
    {
        var svg = Start(chart, frame);
        svg.Append("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
        Title(svg, chart, frame);
        var plot = frame.Plot;
        var total = 0m;
        for (var index = 0; index < data.Labels.Count; index++)
            total += data.Values[index, 0];
        var radius = Math.Min(plot.W, plot.H) / 2;
        if (chart.ShowValues)
            radius = Math.Max(4, radius - frame.Font * 1.4);
        var cx = plot.X + plot.W / 2;
        var cy = plot.Y + plot.H / 2;
        var angle = 0d;
        for (var index = 0; index < data.Labels.Count; index++)
        {
            var value = data.Values[index, 0];
            var sweep = total == 0 ? 0 : (double)(value / total) * 360d;
            var color = data.Series[index].Color;
            if (sweep >= 359.9 || data.Labels.Count == 1)
            {
                svg.Append("<circle class=\"chart-slice\" data-point=\"").Append(index.ToString(CultureInfo.InvariantCulture))
                    .Append("\" data-value=\"").Append(Raw(value))
                    .Append("\" cx=\"").Append(Num(cx))
                    .Append("\" cy=\"").Append(Num(cy))
                    .Append("\" r=\"").Append(Num(radius))
                    .Append("\" fill=\"").Append(color).Append("\"/>");
            }
            else if (sweep > 0.05)
            {
                var start = Polar(cx, cy, radius, angle);
                var end = Polar(cx, cy, radius, angle + sweep);
                var large = sweep > 180 ? 1 : 0;
                svg.Append("<path class=\"chart-slice\" data-point=\"").Append(index.ToString(CultureInfo.InvariantCulture))
                    .Append("\" data-value=\"").Append(Raw(value))
                    .Append("\" fill=\"").Append(color)
                    .Append("\" stroke=\"#ffffff\" stroke-width=\"0.35\" d=\"M ")
                    .Append(Num(cx)).Append(' ').Append(Num(cy))
                    .Append(" L ").Append(Num(start.X)).Append(' ').Append(Num(start.Y))
                    .Append(" A ").Append(Num(radius)).Append(' ').Append(Num(radius))
                    .Append(" 0 ").Append(large.ToString(CultureInfo.InvariantCulture))
                    .Append(" 1 ").Append(Num(end.X)).Append(' ').Append(Num(end.Y))
                    .Append(" Z\"/>");
            }

            if (chart.ShowValues && sweep >= 18)
            {
                var at = Polar(cx, cy, radius * 0.62, angle + sweep / 2);
                Text(svg, "chart-value", Format(value, chart.Format, culture), at.X, at.Y, "middle", "central");
            }

            angle += sweep;
        }

        Legend(svg, data, frame);
        svg.Append("</svg>");
        return svg.ToString();
    }

    private static void CategoryLabelsBottom(StringBuilder svg, PlotData data, Frame frame)
    {
        var plot = frame.Plot;
        var slot = plot.W / data.Labels.Count;
        var longest = 0;
        foreach (var label in data.Labels)
            longest = Math.Max(longest, Trim(label, 48).Length);
        var rotate = data.Labels.Count > 6 || longest > 8;
        for (var index = 0; index < data.Labels.Count; index++)
        {
            var x = plot.X + slot * (index + 0.5);
            var y = plot.Y + plot.H + frame.Font * 0.95;
            if (rotate)
            {
                Text(svg, "chart-category", Trim(data.Labels[index], 48), x, y, "end", null,
                    "rotate(-45 " + Num(x) + " " + Num(y) + ")");
            }
            else
                Text(svg, "chart-category", Trim(data.Labels[index], 48), x, y, "middle", null, null);
        }
    }

    private static void CategoryLabelsLeft(StringBuilder svg, PlotData data, Frame frame)
    {
        var plot = frame.Plot;
        var slot = plot.H / data.Labels.Count;
        for (var index = 0; index < data.Labels.Count; index++)
        {
            var y = plot.Y + slot * (index + 0.5);
            Text(svg, "chart-category", Trim(data.Labels[index], 24), plot.X - 1.2, y, "end", "central", null);
        }
    }

    private static void TickLabels(StringBuilder svg, ChartBlock chart, Frame frame, CultureInfo culture, decimal min, decimal max, bool horizontal)
    {
        var plot = frame.Plot;
        foreach (var tick in Ticks(min, max))
        {
            var label = Format(tick, chart.Format, culture);
            if (horizontal)
            {
                var x = plot.X + Span(tick, min, max) * plot.W;
                Text(svg, "chart-tick", label, x, plot.Y + plot.H + frame.Font * 0.95, "middle", null, null);
            }
            else
            {
                var y = plot.Y + (1 - Span(tick, min, max)) * plot.H;
                Text(svg, "chart-tick", label, plot.X - 1.2, y, "end", "central", null);
            }
        }
    }

    private static void AxisTitles(StringBuilder svg, ChartBlock chart, Frame frame, bool horizontal)
    {
        var plot = frame.Plot;
        if (!string.IsNullOrWhiteSpace(chart.XAxis))
        {
            var y = frame.LegendPosition == ChartLegendPosition.Bottom && frame.ShowLegend
                ? frame.Legend.Y - frame.Font * 0.2
                : frame.Height - frame.Font * 0.4;
            if (horizontal)
                y = plot.Y + plot.H + frame.Font * 2.1;
            Text(svg, "chart-axis", Trim(chart.XAxis, 80), plot.X + plot.W / 2, y, "middle", null, null);
        }

        if (!string.IsNullOrWhiteSpace(chart.YAxis))
        {
            var x = frame.Font * 0.7;
            var y = plot.Y + plot.H / 2;
            Text(svg, "chart-axis", Trim(chart.YAxis, 80), x, y, "middle", "central",
                "rotate(-90 " + Num(x) + " " + Num(y) + ")");
        }
    }

    private static void Legend(StringBuilder svg, PlotData data, Frame frame)
    {
        if (!frame.ShowLegend || data.Series.Count == 0)
            return;

        var font = frame.Font;
        var swatch = Math.Max(2.4, font * 0.85);
        if (frame.LegendSide)
        {
            var y = frame.Legend.Y;
            foreach (var series in data.Series)
            {
                var name = Trim(series.Name, 40);
                svg.Append("<rect class=\"chart-swatch\" x=\"").Append(Num(frame.Legend.X))
                    .Append("\" y=\"").Append(Num(y))
                    .Append("\" width=\"").Append(Num(swatch))
                    .Append("\" height=\"").Append(Num(swatch))
                    .Append("\" fill=\"").Append(series.Color).Append("\"/>");
                Text(svg, "chart-legend", name, frame.Legend.X + swatch + 1.2, y + swatch / 2, "start", "central", null);
                y += font + 1.5;
                if (y > frame.Legend.Y + frame.Legend.H)
                    break;
            }

            return;
        }

        var x = frame.Legend.X;
        var rowY = frame.Legend.Y;
        var limit = frame.Legend.X + frame.Legend.W;
        foreach (var series in data.Series)
        {
            var name = Trim(series.Name, 40);
            var item = swatch + 1.2 + name.Length * font * 0.5 + 3;
            if (x > frame.Legend.X && x + item > limit + 1)
            {
                x = frame.Legend.X;
                rowY += font + 1.6;
            }

            if (rowY > frame.Legend.Y + frame.Legend.H)
                break;
            svg.Append("<rect class=\"chart-swatch\" x=\"").Append(Num(x))
                .Append("\" y=\"").Append(Num(rowY))
                .Append("\" width=\"").Append(Num(swatch))
                .Append("\" height=\"").Append(Num(swatch))
                .Append("\" fill=\"").Append(series.Color).Append("\"/>");
            Text(svg, "chart-legend", name, x + swatch + 1.2, rowY + swatch / 2, "start", "central", null);
            x += item;
        }
    }

    private static void Title(StringBuilder svg, ChartBlock chart, Frame frame)
    {
        if (string.IsNullOrWhiteSpace(chart.Title))
            return;
        Text(svg, "chart-title", Trim(chart.Title, 120), frame.Width / 2, frame.Font * 1.15, "middle", null, null, frame.Font * 1.15);
    }

    private static StringBuilder Start(ChartBlock chart, Frame frame)
    {
        var label = chart.Kind switch
        {
            ChartKind.Line => "Line chart",
            ChartKind.Pie => "Pie chart",
            _ => chart.Horizontal ? "Horizontal bar chart" : "Bar chart"
        };
        if (!string.IsNullOrWhiteSpace(chart.Title))
            label = label + " " + chart.Title.Trim();

        var svg = new StringBuilder();
        svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ")
            .Append(Num(frame.Width)).Append(' ').Append(Num(frame.Height))
            .Append("\" width=\"").Append(Num(frame.Width)).Append("mm\" height=\"").Append(Num(frame.Height))
            .Append("mm\" role=\"img\" aria-label=\"").Append(Encode(label))
            .Append("\" data-chart=\"").Append(chart.Kind switch
            {
                ChartKind.Line => "line",
                ChartKind.Pie => "pie",
                _ => "bar"
            }).Append('"');
        if (chart.Kind == ChartKind.Bar && chart.Horizontal)
            svg.Append(" data-orientation=\"horizontal\"");
        svg.Append(" font-family=\"").Append(Encode(frame.Family))
            .Append("\" font-size=\"").Append(Num(frame.Font)).Append('"');
        if (frame.Bold)
            svg.Append(" font-weight=\"700\"");
        if (frame.Italic)
            svg.Append(" font-style=\"italic\"");
        svg.Append(" fill=\"").Append(frame.Ink).Append("\">");
        return svg;
    }

    private static Frame Layout(ChartBlock chart, PlotData data)
    {
        var width = (double)Width(chart);
        var height = (double)Height(chart);
        var fontPt = chart.Style?.FontSizePt ?? 8m;
        if (fontPt < 6)
            fontPt = 6;
        else if (fontPt > 28)
            fontPt = 28;
        var font = (double)fontPt * 25.4 / 72.0;
        var pad = Math.Max(1.6, font * 0.55);
        var pie = chart.Kind == ChartKind.Pie;
        var horizontal = !pie && chart.Kind == ChartKind.Bar && chart.Horizontal;
        var legend = chart.LegendPosition;
        if (!Enum.IsDefined(legend))
            legend = ChartLegendPosition.Bottom;
        var showLegend = chart.ShowLegend && data.Series.Count > 0;
        double legendBreadth = 0;
        var legendRows = 1;
        if (showLegend)
        {
            if (legend is ChartLegendPosition.Left or ChartLegendPosition.Right)
            {
                var longest = 0;
                foreach (var series in data.Series)
                    longest = Math.Max(longest, Trim(series.Name, 40).Length);
                legendBreadth = Math.Min(width * 0.4, Math.Max(16, longest * font * 0.5 + font + 6));
                legendRows = data.Series.Count;
            }
            else
            {
                var inner = Math.Max(20, width - pad * 2);
                var used = 0d;
                legendRows = 1;
                foreach (var series in data.Series)
                {
                    var item = font + Trim(series.Name, 40).Length * font * 0.5 + 6;
                    if (used > 0 && used + item > inner)
                    {
                        legendRows++;
                        used = item;
                    }
                    else
                        used += item;
                }

                legendBreadth = legendRows * (font + 1.6);
            }
        }

        var top = pad;
        var bottom = pad;
        var left = pad;
        var right = pad;
        if (!string.IsNullOrWhiteSpace(chart.Title))
            top += font * 1.7;
        if (showLegend && legend == ChartLegendPosition.Top)
            top += legendBreadth + 1;
        if (showLegend && legend == ChartLegendPosition.Bottom)
            bottom += legendBreadth + 1.2;
        if (showLegend && legend == ChartLegendPosition.Left)
            left += legendBreadth + 1;
        if (showLegend && legend == ChartLegendPosition.Right)
            right += legendBreadth + 1;

        if (!pie && !string.IsNullOrWhiteSpace(chart.YAxis))
            left += font + 1.4;
        if (!pie && !string.IsNullOrWhiteSpace(chart.XAxis))
            bottom += font + 1.2;

        if (!pie && !horizontal)
        {
            left += Math.Max(11, font * 4.4);
            var longest = 0;
            foreach (var label in data.Labels)
                longest = Math.Max(longest, Trim(label, 48).Length);
            var rotate = data.Labels.Count > 6 || longest > 8;
            bottom += rotate ? Math.Min(26, font + longest * font * 0.5 * 0.75) : font + 1.6;
            if (chart.ShowValues)
                top += font;
        }
        else if (horizontal)
        {
            var longest = 0;
            foreach (var label in data.Labels)
                longest = Math.Max(longest, Trim(label, 24).Length);
            left += Math.Min(width * 0.36, Math.Max(font * 4, longest * font * 0.52 + 2));
            bottom += font + 1.6;
            if (chart.ShowValues)
                right += font * 3.4;
        }

        var plotW = width - left - right;
        var plotH = height - top - bottom;
        if (plotW < width * 0.22)
        {
            plotW = width * 0.22;
            left = Math.Max(pad, width - right - plotW);
        }

        if (plotH < height * 0.22)
        {
            plotH = height * 0.22;
            top = Math.Max(pad, height - bottom - plotH);
        }

        var legendBox = legend switch
        {
            ChartLegendPosition.Top => new Box(pad, string.IsNullOrWhiteSpace(chart.Title) ? pad : font * 1.85, width - pad * 2, legendBreadth),
            ChartLegendPosition.Left => new Box(pad, top, legendBreadth, Math.Max(legendBreadth, plotH)),
            ChartLegendPosition.Right => new Box(width - pad - legendBreadth, top, legendBreadth, Math.Max(legendBreadth, plotH)),
            _ => new Box(pad, height - pad - legendBreadth, width - pad * 2, legendBreadth)
        };

        return new Frame
        {
            Width = width,
            Height = height,
            Font = font,
            Family = StyleRules.FontStack(chart.Style?.FontFamily),
            Ink = StyleRules.IsHexColor(chart.Style?.Color) ? chart.Style!.Color! : "#374151",
            Bold = chart.Style?.Bold == true,
            Italic = chart.Style?.Italic == true,
            Plot = new Box(left, top, plotW, plotH),
            Legend = legendBox,
            LegendSide = legend is ChartLegendPosition.Left or ChartLegendPosition.Right,
            LegendPosition = legend,
            ShowLegend = showLegend
        };
    }

    private static (decimal Min, decimal Max, bool Ignored) Axis(List<decimal> values, decimal? minimum, decimal? maximum)
    {
        var dataMin = values.Count == 0 ? 0 : values.Min();
        var dataMax = values.Count == 0 ? 0 : values.Max();
        if (minimum is decimal low && maximum is decimal high && low >= high)
            return (Automatic(dataMin, dataMax).Min, Automatic(dataMin, dataMax).Max, true);

        var auto = Automatic(dataMin, dataMax);
        var min = minimum ?? auto.Min;
        var max = maximum ?? auto.Max;
        if (min >= max)
            return (auto.Min, auto.Max, true);
        return (min, max, false);
    }

    private static (decimal Min, decimal Max) Automatic(decimal dataMin, decimal dataMax)
    {
        var min = dataMin > 0 ? 0 : dataMin;
        var max = dataMax < 0 ? 0 : dataMax;
        if (min == max)
            max = min == 0 ? 1 : min + Math.Abs(min);
        if (min > max)
            (min, max) = (max, min);
        return (min, max);
    }

    private static List<decimal> Ticks(decimal min, decimal max)
    {
        var span = max - min;
        if (span <= 0)
            return [min];

        decimal step;
        try
        {
            step = NiceStep(span / 4);
        }
        catch (OverflowException)
        {
            step = span / 4;
        }

        if (step <= 0)
            step = span;

        var ticks = new List<decimal>();
        decimal start;
        try
        {
            start = Math.Ceiling(min / step) * step;
        }
        catch (OverflowException)
        {
            return [min, max];
        }

        var guard = start;
        for (var value = start; ticks.Count < 8 && value <= max + step / 1000m; value += step)
        {
            if (value + step / 100000m < min)
                continue;
            ticks.Add(decimal.Round(value, 6, MidpointRounding.AwayFromZero));
            if (value > guard + span * 4)
                break;
        }

        if (ticks.Count == 0)
            ticks.Add(min);
        return ticks;
    }

    private static decimal NiceStep(decimal rough)
    {
        if (rough <= 0)
            return 1;
        var exp = Math.Floor(Math.Log10((double)rough));
        var power = (decimal)Math.Pow(10, exp);
        if (power <= 0)
            return rough;
        var fraction = rough / power;
        var nice = fraction <= 1 ? 1m : fraction <= 2 ? 2m : fraction <= 5 ? 5m : 10m;
        return nice * power;
    }

    private static double Span(decimal value, decimal min, decimal max)
    {
        if (max == min)
            return 0;
        var t = (double)((value - min) / (max - min));
        if (t < 0)
            return 0;
        if (t > 1)
            return 1;
        return t;
    }

    private static (double X, double Y) Polar(double cx, double cy, double radius, double degreesFromTop)
    {
        var radians = (degreesFromTop - 90) * Math.PI / 180d;
        return (cx + radius * Math.Cos(radians), cy + radius * Math.Sin(radians));
    }

    private static void Bar(StringBuilder svg, int point, int series, decimal value, double x, double y, double width, double height, string color)
    {
        svg.Append("<rect class=\"chart-bar\" data-point=\"").Append(point.ToString(CultureInfo.InvariantCulture))
            .Append("\" data-series=\"").Append(series.ToString(CultureInfo.InvariantCulture))
            .Append("\" data-value=\"").Append(Raw(value))
            .Append("\" x=\"").Append(Num(x))
            .Append("\" y=\"").Append(Num(y))
            .Append("\" width=\"").Append(Num(width))
            .Append("\" height=\"").Append(Num(height))
            .Append("\" fill=\"").Append(color).Append("\"/>");
    }

    private static void Line(StringBuilder svg, string className, double x1, double y1, double x2, double y2, string stroke, double width)
    {
        svg.Append("<line class=\"").Append(className)
            .Append("\" x1=\"").Append(Num(x1))
            .Append("\" y1=\"").Append(Num(y1))
            .Append("\" x2=\"").Append(Num(x2))
            .Append("\" y2=\"").Append(Num(y2))
            .Append("\" stroke=\"").Append(stroke)
            .Append("\" stroke-width=\"").Append(Num(width)).Append("\"/>");
    }

    private static void Text(StringBuilder svg, string className, string text, double x, double y, string anchor, string? baseline, string? transform = null, double? size = null)
    {
        svg.Append("<text class=\"").Append(className).Append("\" x=\"").Append(Num(x)).Append("\" y=\"").Append(Num(y))
            .Append("\" text-anchor=\"").Append(anchor).Append('"');
        if (baseline is not null)
            svg.Append(" dominant-baseline=\"").Append(baseline).Append('"');
        if (size is double fontSize)
            svg.Append(" font-size=\"").Append(Num(fontSize)).Append('"');
        if (className == "chart-title")
            svg.Append(" font-weight=\"700\"");
        if (transform is not null)
            svg.Append(" transform=\"").Append(transform).Append('"');
        svg.Append('>').Append(Encode(text)).Append("</text>");
    }

    private static List<JsonElement> Rows(DataScope scope, string path)
    {
        var rows = new List<JsonElement>();
        if (!scope.TryGet(path, out var array) || array.ValueKind != JsonValueKind.Array)
            return rows;

        foreach (var row in array.EnumerateArray())
        {
            if (row.ValueKind == JsonValueKind.Object)
                rows.Add(row);
        }

        return rows;
    }

    private static string LabelOf(DataScope scope, JsonElement row, string? path, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(path) || !TryCell(scope, row, path, out var value))
            return "(blank)";
        var text = DataValues.Format(value, null, culture).Trim();
        return text.Length == 0 ? "(blank)" : text;
    }

    private static decimal? ValueOf(DataScope scope, JsonElement row, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !TryCell(scope, row, path, out var value))
            return null;
        return DataValues.AsDecimal(value);
    }

    private static bool TryCell(DataScope scope, JsonElement row, string path, out JsonElement value)
    {
        if (scope.Item is not null && DataScope.TryScopePrefix(path, out _, out _))
            return scope.TryGet(path, out value);
        return DataValues.TryResolve(row, path, out value);
    }

    private static string ColorFor(string? color, int index)
    {
        if (StyleRules.IsHexColor(color))
            return color!;
        return Palette[index % Palette.Length];
    }

    private static string Format(decimal value, string? format, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(format))
            return value.ToString("0.##", culture);
        try
        {
            return value.ToString(format, culture);
        }
        catch (FormatException)
        {
            return value.ToString("0.##", culture);
        }
    }

    private static string Trim(string? text, int limit)
    {
        var value = (text ?? "").Trim();
        if (value.Length <= limit)
            return value;
        return value[..(limit - 1)] + "…";
    }

    private static string Raw(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Num(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            value = 0;
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? "");

    private sealed class PlotData
    {
        public List<string> Labels { get; set; } = [];

        public List<SeriesPaint> Series { get; set; } = [];

        public decimal[,] Values { get; set; } = new decimal[0, 0];

        public List<string> Notes { get; } = [];

        public string? Problem { get; set; }
    }

    private sealed record SeriesPaint(string Name, string Color);

    private readonly record struct Box(double X, double Y, double W, double H);

    private sealed class Frame
    {
        public double Width { get; init; }

        public double Height { get; init; }

        public double Font { get; init; }

        public string Family { get; init; } = "";

        public string Ink { get; init; } = "#374151";

        public bool Bold { get; init; }

        public bool Italic { get; init; }

        public Box Plot { get; init; }

        public Box Legend { get; init; }

        public bool LegendSide { get; init; }

        public ChartLegendPosition LegendPosition { get; init; }

        public bool ShowLegend { get; init; }
    }
}
