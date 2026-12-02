# Setup and creating reports

See Attached builds the report that rides along as an attachment. The definition is the layout, saved as JSON. The data is a separate JSON object. A `.rcdata` file stores that object with field types, and more than one report can compile it. .NET binds them and compiles one HTML file. A browser shows that HTML. Playwright prints the same HTML to PDF.

The invoice files in `fixtures/invoice` are a complete example. `definition.json` is the layout. `data.json` is the object the layout binds. `fixtures/orders` is a second example: nested repeats, four columns, a rule, and bordered panels. `fixtures/watermark` is a third: a DRAFT watermark behind a multi-page notice. `fixtures/barcode` is a shipping label with sample tracking numbers, a QR code, and the other symbologies. The numbers are made up.

## Requirements

- .NET 10 SDK. `global.json` asks for SDK `10.0.302` or a later 10.x release.
- Windows, for the WPF builder. The WebView2 runtime must be installed.
- Node.js, only if you run the Next.js sample.
- Chromium, only if you export PDF. The steps below install it.

## Get the code

```powershell
git clone https://github.com/SDI-AI/see-attached
Set-Location see-attached
dotnet build ReportCreator.slnx
```

Compiler tests do not need a browser:

```powershell
dotnet test --project tests/ReportCreator.Compile.Tests
```

Run `dotnet test` with no extra flags. This repo uses Microsoft.Testing.Platform, and flags such as `--nologo` are rejected.

## Install Chromium for PDF

Build an app that references `ReportCreator.Pdf` first. The class library does not copy `Microsoft.Playwright.dll` next to `playwright.ps1`, so run the script from a program output folder:

```powershell
dotnet build tests/ReportCreator.Pdf.Tests
pwsh tests/ReportCreator.Pdf.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
```

Use the same command from `samples/viewer-blazor/bin/Debug/net10.0` or `src/ReportCreator.Builder/bin/Debug/net10.0-windows` after you have built that app, if you export PDF from there.

## Create a report in the builder

```powershell
dotnet run --project src/ReportCreator.Builder
```

The window has the block list on the left, the PDF preview in the middle, and the property panel on the right. The preview is the same PDF export the File menu writes. It refreshes about half a second after you change the report or the data. Choosing another block does not reprint.

1. Choose **File → New**, or **File → New invoice sample** to open the invoice with its sample data.
2. Choose **Page setup** and set the paper, orientation, and margins. Lengths are millimetres. Page header and page footer heights are millimetres too. `0` means 14 mm when that band has blocks, and the number strip is 6 mm when page numbers are on. Page numbers are none, bottom left, bottom center, or bottom right, and they print as `Page 1 of 2`. Uncheck **Number the first page** to leave that number off page 1. The page header still prints there.
3. In the block list, pick Header, Body, Footer, Page header, or Page footer, pick a block kind, and click **Add**.
4. Select the block and edit it in the property panel.
5. Use **Up**, **Down**, and **Delete** to reorder the list.
6. Open the **Data** expander. It shows the data file name. **Edit data** opens one window. The left side is a tree of nodes, starting at the data document. **+** on the root, an object, or a **1:N** adds a field under that node. An object nests its fields. Set a nested field to **1:N** to make a collection, such as `invoice.items`: `invoice` is one object, and `items` is the collection on it. The tree under that collection is the fields on every item. Select a node to edit its name and type in the same window. A leaf that is not inside a 1:N has one sample value. A 1:N node edits the sample items. **Insert missing fields** adds paths this report binds and leaves values you already typed. **Open** and **Save**, or **File → Open data** and **File → Save data**, load and write `.rcdata`. Open still accepts a plain JSON object such as `fixtures/invoice/data.json`. That file is not stored in the report. Open the same data with another report and it compiles the same values. **File → Save** writes the layout only.
7. Choose **File → Save as**. A `.json` file is the definition. A `.rcreport` file is a zip that contains `definition.json`.
8. Choose **File → Export HTML** or **File → Export PDF**.

Header, body, and footer each print once. Page header and page footer repeat on every page as table groups, so a full page keeps the body above the footer and below the header. Page numbers stay in the bottom margin. Put the letterhead in the page header and a one-time title in the report header.

## Parameters and print fields

A parameter is a value the caller passes next to the data. Declare it on the report. `kind` is `string`, `number`, `int`, `decimal`, `date`, or `bool`. `default` is optional. A missing parameter uses that default. A blank value does not. `required` is for a data source: the fetch does not run until the value or the default is present.

```json
"parameters": [
  { "name": "copies", "kind": "number", "default": "1" }
]
```

In text, write `{param.copies}` or `{param.copies:0}`. A field path can be `param.copies`. `{param.customer.name}` is still a data path, because a parameter name has no dot.

Three print fields are not data, and they are not stored on the sample JSON: `{report.name}`, `{print.date}`, and `{print.time}`. A format uses the same .NET date patterns as a field, for example `{print.date:MMMM d, yyyy}`. Pass `CompileOptions.Clock` when the printed time must stay fixed. Page numbers are not tokens. They stay in the page margin.

```csharp
using System.Globalization;
using System.Text.Json;
using ReportCreator.Compile;

var html = ReportCompiler.Compile(definition, data, new CompileOptions
{
    Culture = CultureInfo.GetCultureInfo("en-US"),
    Clock = new DateTimeOffset(2026, 3, 14, 15, 4, 0, TimeSpan.Zero),
    Parameters = JsonSerializer.SerializeToElement(new { copies = 2 })
});
```

`PdfExportOptions` takes the same `Parameters` object and `Clock` when you export PDF. The compiler does not prompt. The Blazor sample reads the query string and shows a form when the report declares parameters.

## Read rows from SQL Server

A data source is optional. The report names a connection. It does not store the connection string.

```json
"parameters": [
  { "name": "orderId", "kind": "int", "required": true }
],
"dataSources": [
  {
    "name": "lines",
    "kind": "sql",
    "connection": "Orders",
    "command": "SELECT sku, qty, price FROM lines WHERE orderId = @orderId"
  }
]
```

`@orderId` is sent as a parameter. The query stays a single `SELECT`. Put the connection string in the host, not in the file:

```text
ConnectionStrings__Orders=Server=tcp:localhost,1433;Database=sample;User ID=reader;Password=<from the host secret store>;Encrypt=True
```

The same value can live at `ReportCreator:Secrets:Orders` or in `REPORTCREATOR_SECRET_Orders`. The SQL provider registers `Microsoft.Data.SqlClient`. For Postgres or SQLite, register that factory before the fetch and set `provider` on the source:

```csharp
// Npgsql is the host's package. This repo does not reference it.
DbProviderFactories.RegisterFactory("Npgsql", NpgsqlFactory.Instance);
```

```csharp
using System.Text.Json;
using ReportCreator.Compile;

var settings = DataSourceSettings.ForHost(configuration);
var warnings = new List<string>();
var html = await DataSourceEngine.CompileAsync(definition, data: null, new CompileOptions
{
    Warnings = warnings,
    Parameters = JsonSerializer.SerializeToElement(new { orderId = 7 })
}, settings);
```

`configuration` is the host's `IConfiguration`. The rows are a JSON array at `lines`. A table binds `dataPath` to `lines`. The command timeout defaults to 30 seconds and the fetch keeps at most 1000 rows. Give the database login read permission only. A failed query adds a warning and an empty array. The HTML still compiles. Pass a JSON object as `data` and the sources are not called.

The builder's **Data sources** window adds the source, tests the connection with `SELECT 1`, and previews the first 20 rows. The PDF preview keeps using the open data file.

## Read rows from an HTTP API

An HTTP source is a GET. The URL can include `{orderId}`. The value is URL-encoded. `jsonPath` picks the array or object out of the response. Headers name secrets. They do not contain the key.

```json
{
  "name": "lines",
  "kind": "http",
  "url": "https://api.example.test/orders/{orderId}/lines",
  "jsonPath": "rows",
  "headers": [
    { "name": "Authorization", "secret": "CatalogKey" }
  ]
}
```

Allow the host, and store the header value, before the fetch:

```text
REPORTCREATOR_HTTP_HOSTS=api.example.test
REPORTCREATOR_SECRET_CatalogKey=Bearer <from the host secret store>
```

`ReportCreator:HttpHosts` is the same list, separated by commas. Until a host is listed, the request is not sent. The response is capped at 1 MB and the request at 30 seconds. A redirect is not followed. A relative URL such as `/orders/{orderId}` uses the connection secret as the base URL. A missing required parameter is reported and nothing is fetched. OAuth, write-back, caching, and live refresh are not in this version.

`fixtures/notice` has a string parameter and no data source. The Blazor sample shows it as Notice. Open `http://localhost:5250/?fixture=notice&heading=Sample` or type the heading in the form.

## See the invoice

Blazor compiles the fixture, then shows zoom, print, and Make PDF at `http://localhost:5250`:

```powershell
dotnet run --project samples/viewer-blazor --launch-profile http
```

The Next.js sample only displays HTML. Compile the fixture, then start the page from `samples/viewer-next`:

```powershell
dotnet run --project samples/render-fixture
Set-Location samples/viewer-next
npm install
npm run dev
```

Run `npm` inside `samples/viewer-next`. Do not add a `package.json` at the repository root.

## Blocks

Every block needs its own id: letters, digits, `_`, or `-`, up to 64 characters. **Keep together** asks the printer not to split that block. A missing data path prints nothing. Values are HTML-encoded. Formats are .NET number or date formats, and the culture is chosen when you compile.

| Block | Use it for |
| --- | --- |
| Text | Words, plus `{path}` or `{path:format}` tokens. A newline in the text is a line break. Font family, italic, underline, and line height are stored on the block. `runs` is a list of pieces with their own bold, italic, and underline. A run can set `path` instead of text. `spaceBeforeMm` and `spaceAfterMm` are the paragraph gap. |
| Field | One value, such as `invoice.billTo.name`. Same font, bold, italic, underline, color, and alignment as text. |
| Rule | A horizontal line. Thickness and color are on the block. |
| Panel | A group of blocks with its own padding, border, and background. |
| Repeat | One copy of its blocks for each object in an array. Inside it, `{item.name}` is the current object, `{parent.name}` is the enclosing object, and `{root.company}` is the document. A repeat can contain another repeat. **Keep each item together** avoids splitting an item that fits on the next page. **Break before later items** starts each item after the first on a new page. |
| Image | An `https://` URL, or a PNG, JPEG, GIF, or WebP data URI stored in the JSON. `sourcePath` reads that same kind of value from the data, for example `item.photo`. `fit` is `none` or `contain`. Width and height are millimetres. A missing value, or a block hidden by show-when, draws no image. |
| Spacer | Empty vertical room, in millimetres. |
| Columns | One to eight columns. Set `widthMm` or `weight` on a column. A column with neither shares the remaining width. The builder can add a text, field, spacer, table, or panel inside a column. A columns block may contain one more columns block, and that inner block cannot contain another. |
| Table | Rows from an array of objects. Column paths are read from each row. Sum, Count, and Avg print in a footer. The header row repeats when the table continues on the next page. A column `widthMm` is written on a `colgroup`, so the width holds when the header is hidden and when a group title spans the table. **Group by** is a path on each row. **Group totals** print under each group. **Running total** replaces that column with the sum so far and starts again at each group. |
| Barcode | A Code 128, Code 39, QR Code, EAN-13, UPC-A, Data Matrix, or PDF417 symbol. `value` is a literal. `path` reads the current record, and a set path wins over `value`. The compiler writes inline SVG at the block's width and height in millimetres. |
| Chart | A bar, line, or pie chart. `dataPath` reads an array, and a set path wins over literal `points`. The compiler writes inline SVG. Width and height are millimetres. |

A text block mixes words and values:

```json
{ "type": "text", "id": "meta", "align": "right",
  "text": "No. {invoice.number}\n{invoice.date:MMMM d, yyyy}" }
```

With culture `en-US`, `{invoice.date:MMMM d, yyyy}` prints `March 14, 2026`. A field is the whole value:

```json
{ "type": "field", "id": "customer", "path": "invoice.billTo.name", "bold": true }
```

A barcode is the same kind of block. `symbology` is `code128`, `code39`, `qrCode`, `ean13`, `upcA`, `dataMatrix`, or `pdf417`. `showText` prints the value under a linear code. `errorCorrection` is `low`, `medium`, `quartile`, or `high`, and only QR Code uses it. `color` and `background` are `#RGB` or `#RRGGBB`. `quietZone` is a module count. Leave it unset for the usual quiet zone: 10 for a linear code, 4 for QR Code, 1 for Data Matrix, and 2 for PDF417. `align` is `left`, `center`, or `right`. The builder adds a barcode from the block list.

```json
{ "type": "barcode", "id": "tracking", "symbology": "code128", "path": "shipment.tracking", "showText": true, "widthMm": 70, "heightMm": 18 }
{ "type": "barcode", "id": "reference", "symbology": "qrCode", "value": "SHIP-REF-2048", "errorCorrection": "medium", "widthMm": 32, "heightMm": 32 }
```

An empty value does not fail the compile. Neither does a value the symbology rejects, such as letters in an EAN-13 or a bad check digit. The block draws a dashed box that says "Invalid barcode". The HTML carries the reason on `data-warning`. Pass a list as `CompileOptions.Warnings` and the compiler adds the same sentence there. EAN-13 takes 12 or 13 digits. Twelve digits gain a check digit. UPC-A takes 11 or 12 digits and follows the same rule. Code 39 allows digits, uppercase letters, a space, and `- . $ / + %`. The text line is only drawn for Code 128, Code 39, EAN-13, and UPC-A. QR Code and Data Matrix scan more reliably when the width and the height match. There is no GS1 mode. Store the value as a string. Saving a report that contains a barcode and no chart writes schema version 6.

A chart is the same kind of block. `kind` is `bar`, `line`, or `pie`. `horizontal` applies to a bar. `dataPath` is the array, `categoryPath` is the category or the pie label, and `series` lists the numeric fields. `points` is the literal data, each with a `label` and a `values` array. A set `dataPath` wins, including when the array is missing or empty. `title`, `showLegend`, `legendPosition` (`bottom`, `top`, `right`, or `left`), `xAxis`, `yAxis`, `showGrid`, `showValues`, `format`, `minimum`, and `maximum` are optional. `color` on a series is `#RGB` or `#RRGGBB`. Leave it unset and the chart uses a built-in palette. Font family, size, bold, italic, and color come from the block style. A pie draws the first series only. A chart keeps the first 8 series and the first 36 points.

```json
{
  "type": "chart",
  "id": "quarters",
  "kind": "bar",
  "title": "Units by quarter",
  "dataPath": "quarters",
  "categoryPath": "name",
  "widthMm": 160,
  "heightMm": 80,
  "showValues": true,
  "format": "0",
  "yAxis": "Units",
  "series": [
    { "name": "Lamps", "path": "lamps", "color": "#1d4ed8" },
    { "name": "Chairs", "path": "chairs", "color": "#0f766e" }
  ]
}
```

```json
{ "type": "chart", "id": "mix", "kind": "pie", "title": "Product mix", "dataPath": "shares", "categoryPath": "label", "series": [{ "name": "Amount", "path": "amount" }] }
{ "type": "chart", "id": "fallback", "kind": "line", "points": [{ "label": "Jan", "values": [40] }, { "label": "Feb", "values": [55] }] }
```

Put the chart inside a repeat when each group should have its own. `dataPath` can be `item.months`. An empty chart draws a dashed box that says "Invalid chart". A pie with no positive value does the same. The HTML carries the reason on `data-warning`. Pass a list as `CompileOptions.Warnings` and the compiler adds the same sentence there. The SVG has no script, so the PDF matches the HTML. The builder adds a chart from the block list. Saving a report that contains a chart writes schema version 7. `fixtures/sales-summary` is a sample. The regions and the amounts are made up.

`fixtures/barcode` is a shipping label you can open in the builder or compile yourself. The Next.js sample shows it after `dotnet run --project samples/render-fixture`, on the Shipping label button. The Blazor sample has the same button. Sales summary is the chart sample, on its own button in both viewers.

A letter can set the typeface on the block. A rule and a panel do not need a free canvas. The same JSON is what the builder saves, what the compiler paints, and what the PDF prints. Schema version 8 is current. A version 1, 2, 3, 4, 5, 6, or 7 file still opens. A report with no data source keeps its version, so a chart still saves as version 7.

```json
{ "type": "text", "id": "greeting", "text": "Dear customer,", "fontFamily": "Times New Roman", "italic": true, "underline": true, "lineHeight": 1.35 }
{ "type": "rule", "id": "rule", "thicknessMm": 0.4, "color": "#111827" }
{ "type": "panel", "id": "notes", "style": { "background": "#f8fafc", "padding": { "top": 3, "right": 3, "bottom": 3, "left": 3 }, "border": { "widthMm": 0.3, "color": "#1f2937" } }, "blocks": [] }
```

Font names are Source Sans 3, Arial, Segoe UI, Times New Roman, Georgia, and Courier New. Source Sans 3 is embedded. The others are used when the computer has them.

A table's `dataPath` points at the array. Each column path is relative to one row:

```json
{
  "type": "table",
  "id": "lines",
  "dataPath": "lines",
  "columns": [
    { "header": "Description", "path": "description" },
    { "header": "Amount", "path": "amount", "format": "C", "align": "right" }
  ],
  "aggregates": [
    { "label": "Total", "columnPath": "amount", "kind": "sum", "format": "C" }
  ]
}
```

The matching data is a JSON object. `C` on `en-US` prints currency, and the footer prints `Total` with the sum:

```json
{
  "invoice": {
    "number": "INV-1001",
    "date": "2026-03-14",
    "billTo": { "name": "Northwind Traders", "city": "Seattle" }
  },
  "lines": [
    { "description": "Widget", "amount": 25 },
    { "description": "Gadget", "amount": 40 }
  ]
}
```

An image is part of the layout, not the data object:

```json
{
  "type": "image",
  "id": "logo",
  "alt": "Logo",
  "widthMm": 40,
  "source": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
}
```

The whole `source` value can be up to 2,000,000 characters. Font size is 6 to 96 points. A page watermark can go up to 120 points. Color is `#RGB` or `#RRGGBB`.

Two aggregates on the same column show only the first one. The aggregate label prints in the first column when that column has no aggregate of its own.

**Show when** hides a block from one path. Leave the path blank to always show it. The kinds are not empty, empty, equals, not equals, greater than, and less than. A comparison needs a value. Numbers compare as decimals. Everything else compares as text. A missing path counts as empty.

```json
{ "type": "text", "id": "paid", "text": "Paid", "when": { "path": "invoice.balance", "kind": "equals", "value": "0" } }
```

A grouped table prints one table per distinct value, in the order it first appears. The group name and the column header both sit in the table head, so a group that crosses a page repeats its title and its columns. An empty key prints `(blank)`. The report total prints on the last group. `breakBeforeGroup` starts each later group on a new page. `keepGroupTogether` keeps a group on one page when it fits. `groupBy` is the text in the group title. `groupKey` is optional and is the identity, so two rows can share a label and stay in different groups.

Any block can set `pageBreakBefore` or `pageBreakAfter`.

```json
{
  "type": "table",
  "id": "lines",
  "dataPath": "lines",
  "groupBy": "customer",
  "breakBeforeGroup": true,
  "columns": [
    { "header": "Customer", "path": "customer" },
    { "header": "Amount", "path": "amount", "format": "0.00", "align": "right", "runningTotal": true }
  ],
  "groupAggregates": [
    { "label": "Subtotal", "columnPath": "amount", "kind": "sum", "format": "0.00" }
  ],
  "aggregates": [
    { "label": "Total", "columnPath": "amount", "kind": "sum", "format": "0.00" }
  ]
}
```

## Page watermark

A watermark is part of page setup. It is there for migrating Crystal Reports underlay watermarks. It repeats on every printed page, behind the body, and it does not take a row in the flow. Page breaks and "Page N of M" stay the same. Omit `watermark`, or set `enabled` to false, and the report prints as before.

Text is one line, up to 80 characters. It is literal text, not a `{path}` token. Font size is 6 to 120 points. Color is `#RGB` or `#RRGGBB`. Leave the color empty and the compiler uses `#C0C0C0`. Opacity is from 0 to 1, with at most two decimal places. Leave it empty and the color is fully opaque. Rotation is from -180 to 180 degrees. Positive is clockwise. Horizontal alignment is left, center, or right. Vertical position is top, center, or bottom.

An image uses the same `https` URL or data URI rules as an image block. Set `widthMm` and `heightMm`, or leave both empty and the image scales within the page.

The builder edits this in **Page setup**. Saving a report that has a watermark and no barcode writes schema version 5. The WPF preview is the PDF, so it matches **Export PDF**. The Blazor and Next.js viewers show one long column; the fixed watermark stays on the window instead of once per paper page.

```json
"watermark": {
  "enabled": true,
  "kind": "text",
  "text": "DRAFT",
  "fontFamily": "Segoe UI",
  "fontSizePt": 120,
  "color": "#C0C0C0",
  "horizontal": "center",
  "vertical": "center"
}
```

## Code samples

Reference `ReportCreator.Compile` to load a report and produce HTML. Reference `ReportCreator.Pdf` as well when you export PDF. Reference `ReportCreator.Blazor` for the viewer component.

```xml
<ItemGroup>
  <ProjectReference Include="..\..\src\ReportCreator.Compile\ReportCreator.Compile.csproj" />
  <ProjectReference Include="..\..\src\ReportCreator.Pdf\ReportCreator.Pdf.csproj" />
</ItemGroup>
```

### Load files and compile

```csharp
using System.Globalization;
using ReportCreator.Compile;
using ReportCreator.Model;

var definition = ReportJson.Read(File.ReadAllText("invoice.definition.json"));
var data = ReportJson.ReadData(File.ReadAllText("invoice.data.json"));

var html = ReportCompiler.Compile(definition, data, new CompileOptions
{
    Culture = CultureInfo.GetCultureInfo("en-US")
});

File.WriteAllText("invoice.html", html);
```

`ReadData` requires a JSON object. The calling code does not read the page layout. It does supply the paths that the definition binds, such as `invoice.number` and `lines`.

### Build the definition in C#

`ReportJson.Write` saves the same JSON the builder saves.

```csharp
using ReportCreator.Model;

var definition = new ReportDefinition
{
    Name = "Invoice",
    Page = new PageSetup
    {
        Paper = PaperKind.A4,
        Orientation = PageOrientation.Portrait,
        Margin = new Margin { Top = 12, Right = 12, Bottom = 12, Left = 12 },
        PageHeaderMm = 12,
        PageNumbers = PageNumberPlacement.BottomCenter
    },
    PageHeader =
    {
        Blocks =
        [
            new TextBlock { Id = "running", Text = "Acme" }
        ]
    },
    Header =
    {
        Blocks =
        [
            new TextBlock { Id = "title", Text = "Invoice", Bold = true, FontSizePt = 28 }
        ]
    },
    Body =
    {
        Blocks =
        [
            new TextBlock
            {
                Id = "meta",
                Align = TextAlign.Right,
                Text = "No. {invoice.number}\n{invoice.date:MMMM d, yyyy}"
            },
            new TableBlock
            {
                Id = "lines",
                DataPath = "lines",
                Columns =
                [
                    new TableColumn { Header = "Description", Path = "description" },
                    new TableColumn
                    {
                        Header = "Amount",
                        Path = "amount",
                        Format = "C",
                        Align = TextAlign.Right
                    }
                ],
                Aggregates =
                [
                    new TableAggregate
                    {
                        Label = "Total",
                        ColumnPath = "amount",
                        Kind = AggregateKind.Sum,
                        Format = "C"
                    }
                ]
            }
        ]
    }
};

File.WriteAllText("invoice.definition.json", ReportJson.Write(definition));
```

### Data built in code

Pass `ReportJson.Options` so the property names are camel case and match the paths.

```csharp
using System.Text.Json;

var data = JsonSerializer.SerializeToElement(new
{
    Invoice = new
    {
        Number = "INV-1001",
        Date = "2026-03-14",
        BillTo = new { Name = "Northwind Traders", City = "Seattle" }
    },
    Lines = new[]
    {
        new { Description = "Widget", Amount = 25m },
        new { Description = "Gadget", Amount = 40m }
    }
}, ReportJson.Options);
```

### A data file other reports can use

Save the values with their types. The report does not point at this file. `Compile` still takes the values object, so a second report can use the same file.

```json
{
  "kind": "data",
  "schemaVersion": 1,
  "name": "Invoice",
  "fields": [
    {
      "name": "invoice",
      "type": "object",
      "fields": [
        { "name": "number", "type": "string" },
        { "name": "date", "type": "date" }
      ]
    },
    {
      "name": "lines",
      "type": "array",
      "fields": [
        { "name": "description", "type": "string" },
        { "name": "amount", "type": "number" }
      ]
    }
  ],
  "values": {}
}
```

A date is `yyyy-MM-dd` or empty. A number is a JSON number, not a numeric string. A bool is `true` or `false`. An array is a list of objects.

```csharp
using System.Globalization;
using ReportCreator.Compile;
using ReportCreator.Model;

var document = DataJson.FromValues(data, "Invoice");
File.WriteAllText("invoice.rcdata", DataJson.Write(document));

var values = DataJson.ReadValues(File.ReadAllText("invoice.rcdata"));
var html = ReportCompiler.Compile(definition, values, new CompileOptions
{
    Culture = CultureInfo.GetCultureInfo("en-US")
});
```

`ReadValues` accepts a `.rcdata` document or a plain JSON object. It rejects a report layout. `FromValues` reads the JSON kinds and builds the field list. Pass `document.Values` to `Compile` and to `ExportAsync`.

### PDF

Keep one browser open and pass the same definition and data. The exporter compiles the HTML itself. Install Chromium first.

```csharp
using ReportCreator.Pdf;

await using var exporter = await ReportPdfExporter.LaunchAsync(new PdfExportOptions
{
    Culture = CultureInfo.GetCultureInfo("en-US")
});

var pdf = await exporter.ExportAsync(definition, data);
await File.WriteAllBytesAsync("invoice.pdf", pdf);
```

Set `Container = true` when the process runs in Azure Container Apps. Leave it off on Windows. The [README](../README.md) has the container notes.

The repository `Dockerfile` publishes the Blazor sample and installs Chromium into `mcr.microsoft.com/dotnet/aspnet:10.0`. Docker must be using Linux containers.

```powershell
docker build -t see-attached .
docker run --rm -p 8080:8080 see-attached
```

Open `http://localhost:8080`. The image sets `REPORTCREATOR_CONTAINER=1`. The sample reads that variable and turns on `Container`. The library does not read it. Give the container at least 1 GB of memory.

### Show the HTML in Blazor

Add the Blazor project reference and the compiled HTML. The component does not bind data. Pass `Pdf` when you want the Download PDF button.

```razor
<ReportViewer Html="@html" Pdf="@pdf" PdfFileName="invoice.pdf" />
```

### Read a .rcreport package

The package is a zip with one entry, `definition.json`. The data stays a separate JSON object.

```csharp
using System.IO.Compression;

using var zip = ZipFile.OpenRead("invoice.rcreport");
var entry = zip.GetEntry("definition.json")
    ?? throw new InvalidDataException("The package has no definition.json.");
using var reader = new StreamReader(entry.Open());
var definition = ReportJson.Read(reader.ReadToEnd());
```

## Where page breaks appear

The builder preview is the PDF, so page breaks, the repeated page header, the repeated page footer, the page numbers, and a page watermark are the printed page. The watermark is a fixed layer under the body. It repeats on a short last page and after an explicit page break, and it does not move the body. The Blazor and Next.js viewers show one paper-width column. Chromium inserts page breaks when that HTML is printed. A table header repeats on the next page. A row, and a block marked keep together, stay on one page.
