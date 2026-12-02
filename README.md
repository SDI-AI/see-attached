# See Attached

https://seeattachedreports.com

Reports are the attachment. The app gets the attention, and the invoice, the statement, and the list wait until someone asks for the PDF. See Attached is an open-source builder for those documents. A report is a header, a body that flows, and a footer. A page header and a page footer can repeat, with page numbers. Tables split by row. It is not a free canvas and not a pixel-perfect form.

The file you save is JSON. HTML is only the render artifact. .NET binds the data and compiles one self-contained HTML file. A browser shows that file. Playwright prints the same HTML to PDF.

This is not a Crystal Reports or RDLC converter. There is no import for `.rpt` or `.rdlc` files. You rebuild the report in JSON and bind a separate data file.

```
definition.json + data.json or .rcdata
        │
        ▼
ReportCreator.Compile (.NET 10)
        │
        ├─ WPF WebView2 preview
        ├─ Blazor iframe
        ├─ Next.js iframe
        └─ Playwright PDF
```

Next.js does not bind data. PDF export compiles from the definition and the data on the server. It does not accept HTML from the browser.

Copyright (c) 2026 Innov8now LLC. License: MIT.

Current version: 1.28.0. There is no NuGet package yet; clone the repo and reference the projects from source.

Setup, the WPF builder, and code samples are in [docs/getting-started.md](docs/getting-started.md).

## What v1 does

- Paper sizes A3, A4, A5, Letter, Legal, Tabloid, and custom. Portrait or landscape. Lengths are millimetres, with at most two decimal places.
- Bands: report header, body, and report footer, each once. Page header and page footer repeat on every page. Page numbers print as "Page N of M" at the bottom left, center, or right.
- Blocks: text, bound field, image, spacer, a row of two or three columns, and a table bound to an array. A block can show or hide from a data path. A table can group rows and carry a running total.
- Bindings are property paths (`customer.name`) and .NET numeric or date format strings. The culture is chosen when you compile. Table aggregates are Sum, Count, and Avg, on the group or on the whole table. Values are HTML-encoded.
- Images are `https` URLs or `data:image` PNG, JPEG, GIF, or WebP.
- Print CSS sets `@page` size and margin, repeats a table header with `thead { display: table-header-group }`, and keeps a table row or a `keepTogether` block from splitting.
- The WPF builder previews the real PDF. The Blazor and Next.js viewers show one paper-width column. Chromium inserts page breaks when that HTML is printed.

## What 1.1 adds

- Parameters are string, number, date, or bool, each with an optional default. Pass a JSON object of values beside the data. A token `{param.name}` uses the same format rules as a field. A missing parameter uses its default. A blank value stays blank.
- Print fields `{report.name}`, `{print.date}`, and `{print.time}` are not data paths. Page numbers stay in the page margin. They are not tokens in flowing text.
- Page setup can leave the page number off the first page. The repeating page header still prints on that page.

## What 1.2 adds

- A block can break the page before itself or after itself.
- A grouped table is one table per group. The group title and the column header both sit in the table head, so they repeat when the group crosses a page. The report total stays on the last group.
- A later group can start on a new page. A group stays on one page when it fits.

## What 1.28 adds

- A barcode block encodes a bound path or a literal value and compiles to inline SVG. The same SVG is what the PDF prints and what the Blazor and Next.js viewers show. This is the sort of mark that is common on migrated Crystal Reports labels and invoices.
- Symbologies are Code 128, Code 39, QR Code, EAN-13, UPC-A, Data Matrix, and PDF417. Width and height are millimetres. A linear code can print the value underneath. QR Code has an error-correction level. Color, background, quiet zone, and alignment are optional.
- An empty value, or a value the symbology cannot encode, draws a dashed box labeled "Invalid barcode" and does not fail the compile. The reason is a `data-warning` attribute. Pass `CompileOptions.Warnings` to collect the same text.
- A chart block draws a bar, line, or pie chart as inline SVG. A bar can be horizontal. The chart binds a collection, or it uses literal points. A set data path wins over the literal points. Width and height are millimetres. Title, legend, axis labels, gridlines, value labels, series colors, a number format, and a minimum or maximum are optional. The font comes from the block style.
- An empty chart, or a chart whose numbers cannot be drawn, shows a dashed box labeled "Invalid chart" and does not fail the compile. The reason is a `data-warning` attribute, and the same sentence is added to `CompileOptions.Warnings` when that list is set. Series past 8 and points past 36 are left out, and that is a warning too.
- Saving a report that has a chart and no data source writes schema version 7. Version 1, 2, 3, 4, 5, and 6 files still open. A barcode without a chart or a data source still saves as version 6. `fixtures/barcode` is a sample shipping label. `fixtures/sales-summary` is a sample chart. The names and amounts are made up.

## Charts

A chart is a block. `kind` is `bar`, `line`, or `pie`. `horizontal` turns a bar chart on its side. `dataPath` reads an array. `categoryPath` is the category, or the pie label. Each entry in `series` is a numeric field. Leave `dataPath` empty to use `points` instead. When both are set, the path wins.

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

A pie uses the same shape, with one series for the value. A repeat can hold a chart, so each group prints its own. The SVG has no script. The PDF prints that SVG. `fixtures/sales-summary` is the sample.

## Data sources

A report can name where its rows come from. The section is optional. A file with no data source keeps the schema version it already had. A file with a data source saves as schema version 8. Versions 1 through 7 still open.

Each source has a name and a kind (`sql` or `http`). SQL also names a connection such as `Orders`. The name is not a connection string. The host resolves it. HTTP can name a connection when the URL is a path, and that secret is the base URL. Fetched values are placed on the data object under the source name, so a table can bind `lines` and a repeat can bind `ticket`. Several sources merge into that one object. If you pass a JSON data object to `Compile`, that object is used and the sources are not called.

```json
{
  "schemaVersion": 8,
  "name": "Pick list",
  "parameters": [
    { "name": "orderId", "kind": "int", "required": true }
  ],
  "dataSources": [
    {
      "name": "ticket",
      "kind": "sql",
      "connection": "Orders",
      "command": "SELECT buyer, city FROM ticket WHERE id = @orderId"
    },
    {
      "name": "lines",
      "kind": "http",
      "url": "https://api.example.test/orders/{orderId}/lines",
      "jsonPath": "rows",
      "headers": [ { "name": "Authorization", "secret": "CatalogKey" } ]
    }
  ]
}
```

SQL is one `SELECT` (or a `WITH` query that reads). `@orderId` is an ADO.NET parameter. The command text is not concatenated with the value. The provider defaults to `Microsoft.Data.SqlClient`. Set `provider` to another ADO.NET invariant name after the host registers that factory, for example `Npgsql` or `Microsoft.Data.Sqlite`.

HTTP is a GET. `{orderId}` and `{param.orderId}` are URL-encoded. `jsonPath` is a dotted path such as `rows` or `$.order`. An array stays an array. An object stays an object. Each header stores the header name and the secret name. The key itself stays in the host.

Parameters are `string`, `number`, `int`, `decimal`, `date`, or `bool`. `default` is optional. `required` means the fetch does not run until the value or the default is present. A missing required parameter is reported as `Parameter 'orderId' is required.` A source that fails (timeout, a refused host, a query error) adds a sentence to `CompileOptions.Warnings` and contributes an empty array. The HTML still compiles.

Limits, set on `DataSourceSettings`: command timeout 30 seconds, 1000 rows, HTTP timeout 30 seconds, 1 MB response. HTTP hosts come from `ReportCreator:HttpHosts` or `REPORTCREATOR_HTTP_HOSTS`. An empty list allows no hosts. Redirects are not followed. The database login should be read-only. Stored procedure result sets, write-back, OAuth, caching, and live refresh are not in this version.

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

`configuration` is the host's `IConfiguration`. A connection string is `ConnectionStrings:Orders` or `ReportCreator:Secrets:Orders` or the environment variable `REPORTCREATOR_SECRET_Orders`. An API key uses the same secret lookup. The Blazor sample reads parameters from the query string (`?fixture=notice&heading=Sample`) and from a form. `fixtures/notice` is the form. It has no data source, so it still saves as schema version 1. The Next.js sample is unchanged. The builder's **Data sources** window edits the list, tests the connection, and previews the first 20 rows. The PDF preview keeps using the open data file.

## What 1.27 adds

- A page watermark prints behind the body on every page. It is there for migrating Crystal Reports underlay watermarks. The mark is text or an image, with horizontal and vertical alignment, a font size from 6 to 120 points, a color, an opacity from 0 to 1, and a rotation. It is not part of the flow, so page breaks, page counts, and page numbers stay where they were. Body text is still capped at 96 points.
- The builder sets it in Page setup. The preview and the PDF export use the same HTML, so the mark matches. The on-screen HTML viewers pin a fixed layer to the window; they do not paginate.
- Report schema version 5 is current. Version 1, 2, 3, and 4 files still open. A file gains version 5 when it is saved with a watermark. `fixtures/watermark` is a sample.

## What 1.26.1 adds

- A quoted font stack stays inside its style attribute. The compiler HTML-encodes style attributes, so later declarations such as padding and background are not dropped.
- The repeating page footer prints at normal weight. Table aggregate totals stay bold.

## What 1.26 adds

- An image can bind `sourcePath` to a PNG or JPEG data URI on the current record. A literal `source` still works. `fit` can be `contain`, which keeps the aspect ratio. A missing value draws nothing, and a hidden image stays hidden.
- A text block can hold runs. Each run is bold, italic, or underline, and can bind a path. The runs are structured text, not HTML. Space before and space after set the paragraph gap.
- Report schema version 4 is current. Version 1, 2, and 3 files still open.

## What 1.25 adds

- A repeat block prints its blocks once for every object in an array, and a repeat can sit inside a repeat. Inside a repeat, `item.` is the current object, `parent.` is the enclosing object, and `root.` is the data document.
- Each repeated item can stay together and can start on a new page. A table can group by a key that is separate from the text it prints, so two rows with the same label and different ids stay in different groups.
- Report schema version 3 is current. Version 1 and 2 files still open.

## What 1.24 adds

- A columns block has from one to eight columns. Each column sets a millimetre width or a weight. A column with neither shares the space that is left. One columns block may sit inside another. A third level is rejected.
- The columns line up at the top, in the builder preview, the HTML, and the PDF.

## What 1.23 adds

- Text and fields can set a font family, italic, underline, and line height. Blocks and panels can set margin, padding, border, and background. A rule is a horizontal line. A panel is a bordered group of blocks. Tables can set font, cell padding, and borders.
- Font names are Source Sans 3, Arial, Segoe UI, Times New Roman, Georgia, and Courier New. Source Sans 3 is embedded. The others are used when the machine has them, and fall back to Source Sans 3.
- Report schema version 2 is current. Version 1 files still open.

## What 1.22 adds

- The repeating page header and page footer take their height in the table flow. The body stops above the footer on every page, and the page number stays in the bottom margin.
- Table column widths are written on a `colgroup`. They still apply when the header row is hidden, and when a group title spans every column.

## What 1.21 adds

- A data file is its own typed JSON document, saved as `.rcdata`. It is not stored inside the report, and any report can compile its values.
- Fields are string, number, date, bool, object, or array. An array is a list of rows. A date is `yyyy-MM-dd` or empty. A number is a JSON number.
- The data file holds a sample schema and sample values together. Edit data opens one window. The left side is a tree of nodes. A plus on the root, an object, or a 1:N adds a field under that node. A collection such as `invoice.items` is a 1:N nested under the invoice object. The right side edits the selected node: name, type, and, for an object, relationship One or 1:N. A leaf that is not inside a 1:N has one sample value. A 1:N node edits the sample items. Open still accepts a plain JSON object of values. Insert missing fields adds paths from the open report and keeps values already set.

## Not in this version

A formula language, raw HTML in text, right-to-left layout, and a free canvas.

## Projects

| Project | Role |
| --- | --- |
| `src/ReportCreator.Model` | Papers, validation, JSON model, typed data documents |
| `src/ReportCreator.Compile` | Definition plus data to HTML, and data-source fetch |
| `src/ReportCreator.Pdf` | Playwright PDF export |
| `src/ReportCreator.Blazor` | Iframe viewer component |
| `src/ReportCreator.Builder` | WPF builder |
| `samples/viewer-blazor` | Blazor host for the invoice fixture |
| `samples/viewer-next` | Next.js host for the same HTML |
| `samples/render-fixture` | Writes `samples/viewer-next/public/invoice.html`, `orders.html`, `barcode.html`, and `sales-summary.html` |
| `fixtures/invoice` | Invoice definition and data |
| `fixtures/orders` | Nested repeats, four columns, and styled panels |
| `fixtures/watermark` | A page watermark on a multi-page notice |
| `fixtures/barcode` | A shipping label with linear codes, a QR code, Data Matrix, and PDF417 |
| `fixtures/sales-summary` | Bar, line, and pie charts, plus one bar chart per region |
| `tests/ReportCreator.Compile.Tests` | HTML checks, no browser |
| `tests/ReportCreator.Pdf.Tests` | Page size, text, and a table that crosses pages |
| `Dockerfile` | Blazor sample image with Chromium installed |

Libraries target `net10.0`. The builder targets `net10.0-windows`. `global.json` pins the .NET 10 SDK.

## Build

```powershell
dotnet build ReportCreator.slnx
dotnet test --project tests/ReportCreator.Compile.Tests
dotnet test --project tests/ReportCreator.Pdf.Tests
```

Run `dotnet test` with no extra flags. This repo uses Microsoft.Testing.Platform, and flags such as `--nologo` are rejected.

PDF export needs Chromium. The class library does not copy `Microsoft.Playwright.dll` next to `playwright.ps1`. Install from the test program's output, which does contain that DLL:

```powershell
pwsh tests/ReportCreator.Pdf.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
```

Use the same command from `samples/viewer-blazor/bin/Debug/net10.0` or `src/ReportCreator.Builder/bin/Debug/net10.0-windows` after you have built that app, if you export PDF from there.

## Viewers

Blazor sample (compiles the invoice, zoom, print, and Make PDF):

```powershell
dotnet run --project samples/viewer-blazor --launch-profile http
```

The page is `http://localhost:5250`. Invoice is the default. Shipping label opens `fixtures/barcode`. Sales summary opens `fixtures/sales-summary`. Notice opens `fixtures/notice`, which has a heading parameter. The value comes from the query string (`?fixture=notice&heading=Sample`) or from the form on the page. A report that has data sources and no `data.json` is fetched with the host configuration. The report iframe is sandboxed with `allow-same-origin` and `allow-modals` only, so report markup cannot run script. Set `REPORTCREATOR_CONTAINER=1` before launch when the sample itself runs in a locked-down container. The library does not read that variable.

Next.js sample (display only, no PDF button):

```powershell
dotnet run --project samples/render-fixture
Set-Location samples/viewer-next
npm install
npm run dev
```

`npm install` and `npm run dev` must run inside `samples/viewer-next`. Do not add a `package.json` at the repository root. The page has Invoice, Orders, Shipping label, and Sales summary. Shipping label is `fixtures/barcode`, written to `public/barcode.html` by the fixture renderer. Sales summary is `fixtures/sales-summary`, written to `public/sales-summary.html`. Next.js 16 added `@types/node` 26.6.5 as a sample dev dependency the first time `next build` saw TypeScript. It is not used by the .NET libraries.

The WPF builder is `src/ReportCreator.Builder`. File menu: new report, the invoice sample, open and save JSON or a `.rcreport` zip, open and save a `.rcdata` data file, export HTML, and export PDF. Page setup edits paper, orientation, margins, page-header height, page-footer height, page numbers, and whether page 1 is numbered. **Data sources** edits SQL and HTTP sources and the report parameters. Test connection checks the named connection. Preview rows runs the query or the GET and shows the first 20 rows. The report preview itself still uses the open data file. Select a block in the list and edit it in the property panel. The Data expander shows the data file name. Edit data opens one window: a tree of nodes on the left, and the selected node on the right. A plus on the root, an object, or a 1:N adds a field under that node. A collection such as invoice.items is a 1:N nested under the invoice object. The sample values live in that same file. Insert missing fields adds paths the open report binds and leaves values already set. The same data file can be opened with another report. Saving the report does not write the data into it. Reorder with Up and Down. The preview is the PDF, shown in WebView2, and it refreshes about half a second after the report or the data changes. Selecting a block does not reprint. WebView2 needs the WebView2 runtime, and PDF preview needs Chromium installed for the builder output.

## PDF on Azure

Playwright works in Azure Container Apps, Azure Container Instances, AKS, and App Service for Linux containers. It is a poor fit for Azure Functions and for Windows containers.

`PdfExportOptions.Container = true` launches Chromium with `--disable-dev-shm-usage` and `--no-sandbox`. Leave it off on Windows and on a normal VM. Container Apps cannot raise `/dev/shm` or install a custom seccomp profile, which is why those two flags exist. The HTML is the compiler's own output.

The repository `Dockerfile` publishes `samples/viewer-blazor` on `mcr.microsoft.com/dotnet/sdk:10.0`, then runs it on `mcr.microsoft.com/dotnet/aspnet:10.0` with Chromium installed at build time. The official `mcr.microsoft.com/playwright/dotnet` image is for development and may not include the .NET 10 runtime. Build it with Linux containers:

```powershell
docker build -t see-attached .
docker run --rm -p 8080:8080 see-attached
```

The page is `http://localhost:8080`. The image sets `REPORTCREATOR_CONTAINER=1`, so the sample passes `PdfExportOptions.Container`. Give the app at least 1 GB of memory, and 2 GB if several exports run at once. Keep one browser open and open a page per export.

## Fonts

Source Sans 3 regular and bold are embedded in the HTML (Latin subset, SIL Open Font License 1.1). The license is `src/ReportCreator.Compile/Fonts/OFL.txt`. A report can also name Arial, Segoe UI, Times New Roman, Georgia, or Courier New. Those families are not embedded. When the host does not have one, the text uses Source Sans 3. Characters outside the embedded subset fall back to the host's font, so a Linux PDF host can wrap those words differently.

## Dependencies

Nothing else is added without asking.

| Piece | Where | License |
| --- | --- | --- |
| ZXing.Net | Barcode module matrices in the compiler | Apache-2.0 |
| Microsoft.Data.SqlClient | SQL Server data sources | MIT |
| Microsoft.Extensions.Configuration.Abstractions | Host configuration for connection names and API key names | MIT |
| Microsoft.Data.Sqlite | Tests only | MIT |
| Microsoft.Playwright | PDF library and PDF tests | Apache-2.0 |
| Microsoft.Web.WebView2 | WPF builder only | BSD-3-Clause |
| Source Sans 3 regular and bold | Vendored font files | OFL-1.1 |
| next, react, react-dom | Next.js sample only | MIT |
| typescript | Next.js sample, dev only | Apache-2.0 |
| @types/node, @types/react, @types/react-dom | Next.js sample, dev only | MIT |
| xunit.v3 | Tests only | Apache-2.0 |

Not used: QuestPDF, PdfSharp, iText, IronPDF, SelectPdf, PuppeteerSharp, paged.js, pdf.js, NJsonSchema, AvalonDock, or a commercial report suite.
