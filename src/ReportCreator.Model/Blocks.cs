using System.Text.Json.Serialization;

namespace ReportCreator.Model;

public enum TextAlign
{
    Left,
    Center,
    Right
}

public enum ImageFit
{
    None,
    Contain
}

public enum BarcodeSymbology
{
    Code128,
    Code39,
    QrCode,
    Ean13,
    UpcA,
    DataMatrix,
    Pdf417
}

public enum QrErrorCorrection
{
    Low,
    Medium,
    Quartile,
    High
}

public enum AggregateKind
{
    Sum,
    Count,
    Avg
}

public enum ChartKind
{
    Bar,
    Line,
    Pie
}

public enum ChartLegendPosition
{
    Bottom,
    Top,
    Right,
    Left
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextBlock), "text")]
[JsonDerivedType(typeof(FieldBlock), "field")]
[JsonDerivedType(typeof(ImageBlock), "image")]
[JsonDerivedType(typeof(BarcodeBlock), "barcode")]
[JsonDerivedType(typeof(ChartBlock), "chart")]
[JsonDerivedType(typeof(SpacerBlock), "spacer")]
[JsonDerivedType(typeof(ColumnsBlock), "columns")]
[JsonDerivedType(typeof(TableBlock), "table")]
[JsonDerivedType(typeof(RuleBlock), "rule")]
[JsonDerivedType(typeof(PanelBlock), "panel")]
[JsonDerivedType(typeof(RepeatBlock), "repeat")]
public abstract class Block
{
    public string Id { get; set; } = "";

    public bool KeepTogether { get; set; }

    public bool PageBreakBefore { get; set; }

    public bool PageBreakAfter { get; set; }

    public ShowWhen? When { get; set; }

    public BoxStyle? Style { get; set; }
}

public sealed class TextBlock : Block
{
    public string Text { get; set; } = "";

    public decimal FontSizePt { get; set; } = 11;

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    public bool Underline { get; set; }

    public string? FontFamily { get; set; }

    public decimal? LineHeight { get; set; }

    public decimal? SpaceBeforeMm { get; set; }

    public decimal? SpaceAfterMm { get; set; }

    public List<TextRun>? Runs { get; set; }

    public string? Color { get; set; }

    public TextAlign Align { get; set; } = TextAlign.Left;
}

public sealed class TextRun
{
    public string Text { get; set; } = "";

    public string? Path { get; set; }

    public string? Format { get; set; }

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    public bool Underline { get; set; }
}

public sealed class FieldBlock : Block
{
    public string Path { get; set; } = "";

    public string? Format { get; set; }

    public decimal FontSizePt { get; set; } = 11;

    public bool Bold { get; set; }

    public bool Italic { get; set; }

    public bool Underline { get; set; }

    public string? FontFamily { get; set; }

    public decimal? LineHeight { get; set; }

    public string? Color { get; set; }

    public TextAlign Align { get; set; } = TextAlign.Left;
}

public sealed class RuleBlock : Block
{
    public decimal ThicknessMm { get; set; } = 0.3m;

    public string? Color { get; set; }

    public decimal MarginTopMm { get; set; }

    public decimal MarginBottomMm { get; set; }
}

public sealed class PanelBlock : Block
{
    public List<Block> Blocks { get; set; } = [];
}

public sealed class RepeatBlock : Block
{
    public string DataPath { get; set; } = "";

    public List<Block> Blocks { get; set; } = [];

    public bool BreakBeforeItem { get; set; }

    public bool KeepItemTogether { get; set; } = true;
}

public sealed class ImageBlock : Block
{
    public string Source { get; set; } = "";

    public string? SourcePath { get; set; }

    public decimal? WidthMm { get; set; }

    public decimal? HeightMm { get; set; }

    public string Alt { get; set; } = "";

    public ImageFit Fit { get; set; } = ImageFit.None;

    public TextAlign Align { get; set; } = TextAlign.Left;
}

public sealed class BarcodeBlock : Block
{
    public const int MaxValueLength = 2048;

    public const int MaxQuietZone = 32;

    public BarcodeSymbology Symbology { get; set; } = BarcodeSymbology.Code128;

    // Used when Path is empty. A set path wins, the same way an image source path wins.
    public string Value { get; set; } = "";

    public string? Path { get; set; }

    public decimal? WidthMm { get; set; }

    public decimal? HeightMm { get; set; }

    // Linear codes only. QR Code, Data Matrix, and PDF417 ignore it.
    public bool ShowText { get; set; }

    // QR Code only. Other symbologies ignore it.
    public QrErrorCorrection ErrorCorrection { get; set; } = QrErrorCorrection.Medium;

    public string? Color { get; set; }

    public string? Background { get; set; }

    // Modules of quiet zone. Null uses the symbology default.
    public int? QuietZone { get; set; }

    public TextAlign Align { get; set; } = TextAlign.Left;
}

public sealed class ChartSeries
{
    public string Name { get; set; } = "";

    public string Path { get; set; } = "";

    public string? Color { get; set; }
}

public sealed class ChartPoint
{
    public string Label { get; set; } = "";

    public List<decimal> Values { get; set; } = [];
}

public sealed class ChartBlock : Block
{
    public const int MaxSeries = 8;

    public const int MaxPoints = 36;

    public ChartKind Kind { get; set; } = ChartKind.Bar;

    // Bar only. Line and pie ignore it.
    public bool Horizontal { get; set; }

    // Used when DataPath is empty. A set path wins, the same way a barcode path wins.
    public string? DataPath { get; set; }

    // Category for a bar or line. Slice label for a pie.
    public string? CategoryPath { get; set; }

    public List<ChartSeries> Series { get; set; } = [];

    public List<ChartPoint> Points { get; set; } = [];

    public decimal? WidthMm { get; set; }

    public decimal? HeightMm { get; set; }

    public string? Title { get; set; }

    public bool ShowLegend { get; set; } = true;

    public ChartLegendPosition LegendPosition { get; set; } = ChartLegendPosition.Bottom;

    public string? XAxis { get; set; }

    public string? YAxis { get; set; }

    public bool ShowGrid { get; set; } = true;

    public bool ShowValues { get; set; }

    public string? Format { get; set; }

    public decimal? Minimum { get; set; }

    public decimal? Maximum { get; set; }
}

public sealed class SpacerBlock : Block
{
    public decimal HeightMm { get; set; } = 6;
}

public sealed class Column
{
    public List<Block> Blocks { get; set; } = [];

    public decimal? WidthMm { get; set; }

    public decimal? Weight { get; set; }
}

public sealed class ColumnsBlock : Block
{
    public List<Column> Columns { get; set; } = [];

    public decimal? GapMm { get; set; }
}

public sealed class TableColumn
{
    public string Header { get; set; } = "";

    public string Path { get; set; } = "";

    public string? Format { get; set; }

    public TextAlign Align { get; set; } = TextAlign.Left;

    public decimal? WidthMm { get; set; }

    public bool RunningTotal { get; set; }
}

public sealed class TableAggregate
{
    public string? Label { get; set; }

    public string ColumnPath { get; set; } = "";

    public AggregateKind Kind { get; set; } = AggregateKind.Sum;

    public string? Format { get; set; }
}

public sealed class TableBlock : Block
{
    public string DataPath { get; set; } = "";

    public bool ShowHeader { get; set; } = true;

    public string? GroupBy { get; set; }

    public string? GroupKey { get; set; }

    public bool BreakBeforeGroup { get; set; }

    public bool KeepGroupTogether { get; set; }

    public List<TableColumn> Columns { get; set; } = [];

    public List<TableAggregate> Aggregates { get; set; } = [];

    public List<TableAggregate> GroupAggregates { get; set; } = [];

    public TableStyle? TableStyle { get; set; }
}
