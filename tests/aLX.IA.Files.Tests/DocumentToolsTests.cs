using System.Text.Json;
using aLX.IA.Audit;
using ClosedXML.Excel;
using SkiaSharp;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.AI;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace aLX.IA.Files.Tests;

public sealed class DocumentToolsTests : IDisposable
{
    // A 1x1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "alxia-doc-tests", Guid.NewGuid().ToString("N"));
    private readonly FilesSkillOptions _options = new();
    private readonly FilesSkill _skill;

    public DocumentToolsTests()
    {
        Directory.CreateDirectory(_root);

        File.WriteAllBytes(Path.Combine(_root, "manual.pdf"), CreatePdf("Bomba centrifuga BOMBA-12", "Mantenimiento preventivo", "Repuestos"));
        File.WriteAllBytes(Path.Combine(_root, "foto.png"), Png);
        File.WriteAllBytes(Path.Combine(_root, "foto-sin-extension"), Png);
        File.WriteAllBytes(Path.Combine(_root, "plano.bmp"), CreateBmp());
        File.WriteAllBytes(Path.Combine(_root, "plano.tif"), [0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0]);
        File.WriteAllBytes(Path.Combine(_root, "panoramica.png"), CreatePng(3000, 1000));
        File.WriteAllText(Path.Combine(_root, "notas.txt"), "texto normal\n");

        using (var workbook = new XLWorkbook())
        {
            var activos = workbook.AddWorksheet("Activos");
            activos.Cell(1, 1).Value = "Código";
            activos.Cell(1, 2).Value = "Alta";
            activos.Cell(1, 3).Value = "Horas";
            for (var row = 2; row <= 6; row++)
            {
                activos.Cell(row, 1).Value = $"BOMBA-{row}";
                activos.Cell(row, 2).Value = new DateTime(2026, 1, row);
                activos.Cell(row, 3).Value = row * 1.5;
            }

            workbook.AddWorksheet("Órdenes").Cell(1, 1).Value = "OT-1";
            workbook.SaveAs(Path.Combine(_root, "activos.xlsx"));
        }

        using (var reserva = new XLWorkbook())
        {
            reserva.AddWorksheet("Mi hoja").Cell(2, 2).Value = "Bomba de reserva";
            reserva.SaveAs(Path.Combine(_root, "reserva.xlsx"));
        }

        CreateWord(Path.Combine(_root, "procedimiento.docx"));

        _options.Targets["docs"] = new FileTarget { Root = _root };
        _skill = new FilesSkill(_options);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_pdf_is_read_by_pages_with_where_to_continue()
    {
        var first = await _skill.ReadPdfAsync("docs", "manual.pdf", firstPage: 1, maxPages: 2, Ct);

        Assert.Equal(3, first.PageCount);
        Assert.Equal([1, 2], first.Pages.Select(p => p.Page));
        Assert.Contains("BOMBA-12", first.Pages[0].Text, StringComparison.Ordinal);
        Assert.True(first.Pages[0].HasText);
        Assert.True(first.Truncated);
        Assert.Equal(3, first.NextPage);

        var last = await _skill.ReadPdfAsync("docs", "manual.pdf", firstPage: 3, cancellationToken: Ct);
        Assert.Equal("Repuestos", Assert.Single(last.Pages).Text);
        Assert.False(last.Truncated);
        Assert.Null(last.NextPage);
    }

    [Fact]
    public async Task A_sheet_is_read_by_rows_with_the_list_of_sheets()
    {
        var content = await _skill.ReadSheetAsync("docs", "activos.xlsx", maxRows: 3, cancellationToken: Ct);

        Assert.Equal(["Activos", "Órdenes"], content.Sheets.Select(s => s.Name));
        Assert.Equal(6, content.Sheets[0].Rows);
        Assert.Equal("Activos", content.Sheet);
        Assert.Equal(["Código", "Alta", "Horas"], content.Rows[0].Cells);
        Assert.Equal(["BOMBA-2", "2026-01-02", "3"], content.Rows[1].Cells);
        Assert.True(content.Truncated);
        Assert.Equal(4, content.NextRow);

        var rest = await _skill.ReadSheetAsync("docs", "activos.xlsx", startRow: 4, cancellationToken: Ct);
        Assert.Equal([4, 5, 6], rest.Rows.Select(r => r.Row));
        Assert.Null(rest.NextRow);

        var other = await _skill.ReadSheetAsync("docs", "activos.xlsx", sheet: "órdenes", cancellationToken: Ct);
        Assert.Equal("Órdenes", other.Sheet);
        Assert.Equal(["OT-1"], Assert.Single(other.Rows).Cells);

        var unknown = await Assert.ThrowsAsync<ToolException>(
            () => _skill.ReadSheetAsync("docs", "activos.xlsx", sheet: "Costes", cancellationToken: Ct));
        Assert.Equal("unknown_sheet", unknown.Code);
        Assert.Contains("Activos", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_image_is_returned_as_media_whatever_its_name()
    {
        foreach (var path in new[] { "foto.png", "foto-sin-extension" })
        {
            var contents = await _skill.ViewImageAsync("docs", path, Ct);

            var image = Assert.Single(contents.OfType<DataContent>());
            Assert.Equal("image/png", image.MediaType);
            Assert.Equal(Png, image.Data.ToArray());
            Assert.Contains(path, Assert.Single(contents.OfType<TextContent>()).Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Images_have_a_format_and_a_size_limit()
    {
        var tiff = await Assert.ThrowsAsync<ToolException>(() => _skill.ViewImageAsync("docs", "plano.tif", Ct));
        Assert.Equal("unsupported_format", tiff.Code);
        Assert.Contains("TIFF", tiff.Message, StringComparison.Ordinal);

        _options.MaxImageBytes = 10;
        var big = await Assert.ThrowsAsync<ToolException>(() => _skill.ViewImageAsync("docs", "foto.png", Ct));
        Assert.Equal("file_too_large", big.Code);
    }

    [Theory]
    [InlineData("manual.pdf", "file_read_pdf")]
    [InlineData("activos.xlsx", "file_read_sheet")]
    [InlineData("foto.png", "file_view_image")]
    [InlineData("procedimiento.docx", "file_read_word")]
    public async Task Reading_a_document_as_text_points_to_the_right_tool(string path, string tool)
    {
        var exception = await Assert.ThrowsAsync<ToolException>(() => _skill.ReadAsync("docs", path, cancellationToken: Ct));

        Assert.Equal("binary_file", exception.Code);
        Assert.Contains(tool, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_tool_on_the_wrong_format_points_to_the_right_tool()
    {
        var text = await Assert.ThrowsAsync<ToolException>(() => _skill.ReadPdfAsync("docs", "notas.txt", cancellationToken: Ct));
        Assert.Equal("unsupported_format", text.Code);
        Assert.Contains("file_read", text.Message, StringComparison.Ordinal);

        var pdf = await Assert.ThrowsAsync<ToolException>(() => _skill.ReadSheetAsync("docs", "manual.pdf", cancellationToken: Ct));
        Assert.Contains("file_read_pdf", pdf.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Through_the_catalog_an_image_reaches_the_model_as_media_and_the_audit_keeps_its_size()
    {
        var audit = new List<AuditRecord>();
        var catalog = new ToolCatalogBuilder { AuditSink = new ListSink(audit) }.AddSkill(_skill).Build();
        var view = catalog
            .CreateFunctions(() => new InvocationContext("alexander", "test", "none", "c1"))
            .Single(f => f.Name == "file_view_image");

        var result = await view.InvokeAsync(new AIFunctionArguments { ["target"] = "docs", ["path"] = "foto.png" }, Ct);

        var contents = Assert.IsAssignableFrom<IEnumerable<AIContent>>(result);
        Assert.Equal(Png, Assert.Single(contents.OfType<DataContent>()).Data.ToArray());

        var record = Assert.Single(audit);
        Assert.Equal(AuditOutcome.Ok, record.Outcome);
        Assert.Equal(Png.Length, record.Result!.Bytes);
        Assert.Equal(2, record.Result.ItemCount);
        Assert.DoesNotContain("iVBOR", JsonSerializer.Serialize(record), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_word_document_is_read_by_blocks_in_order()
    {
        var first = await _skill.ReadWordAsync("docs", "procedimiento.docx", maxBlocks: 3, cancellationToken: Ct);

        Assert.Equal(7, first.BlockCount);
        Assert.Equal(
            [
                new WordBlock(1, "paragraph", "Procedimiento de engrase", "heading 1"),
                new WordBlock(2, "paragraph", "Engrasar la BOMBA-12\tcada 500 h", null),
                new WordBlock(3, "paragraph", "Visible", null),
            ],
            first.Blocks);
        Assert.True(first.Truncated);
        Assert.Equal(4, first.NextBlock);

        var rest = await _skill.ReadWordAsync("docs", "procedimiento.docx", firstBlock: 4, cancellationToken: Ct);
        Assert.Equal(
            [
                new WordBlock(4, "list_item", "Revisar juntas", null),
                new WordBlock(5, "table_row", "Equipo | Horas", null),
                new WordBlock(6, "table_row", "BOMBA-12 | 500", null),
                new WordBlock(7, "paragraph", "Dentro de un control", null),
            ],
            rest.Blocks);
        Assert.False(rest.Truncated);
        Assert.Null(rest.NextBlock);

        var outline = await _skill.ReadWordAsync("docs", "procedimiento.docx", headingsOnly: true, cancellationToken: Ct);
        Assert.Equal([new WordBlock(1, "paragraph", "Procedimiento de engrase", "heading 1")], outline.Blocks);
        Assert.Equal(7, outline.BlockCount);

        var beyond = await Assert.ThrowsAsync<ToolException>(() => _skill.ReadWordAsync("docs", "procedimiento.docx", firstBlock: 8, cancellationToken: Ct));
        Assert.Equal("invalid_argument", beyond.Code);
    }

    [Fact]
    public async Task Search_looks_inside_pdf_spreadsheets_and_word_and_says_where()
    {
        var result = await _skill.SearchAsync("docs", "bomba-12", cancellationToken: Ct);

        Assert.Equal(
            [
                new FileMatch("manual.pdf", "Bomba centrifuga BOMBA-12", Page: 1),
                new FileMatch("procedimiento.docx", "Engrasar la BOMBA-12 cada 500 h", Block: 2),
                new FileMatch("procedimiento.docx", "BOMBA-12 | 500", Block: 6),
            ],
            result.Matches);
        Assert.Equal(5, result.FilesSearched);
        Assert.Equal(0, result.FilesSkipped);

        var cells = await _skill.SearchAsync("docs", "bomba", filePattern: "*.xlsx", cancellationToken: Ct);
        Assert.Equal(
            ["Activos!A2", "Activos!A3", "Activos!A4", "Activos!A5", "Activos!A6", "'Mi hoja'!B2"],
            cells.Matches.Select(m => m.Cell));

        var orders = await _skill.SearchAsync("docs", "OT-1", cancellationToken: Ct);
        Assert.Equal("Órdenes!A1", Assert.Single(orders.Matches).Cell);
    }

    [Fact]
    public async Task Search_counts_the_documents_it_skips()
    {
        _options.MaxSearchedDocumentBytes = 10;
        File.WriteAllBytes(Path.Combine(_root, "roto.pdf"), "%PDF-1.7 esto no es un PDF"u8.ToArray());

        var result = await _skill.SearchAsync("docs", "bomba", cancellationToken: Ct);

        Assert.Empty(result.Matches);
        Assert.Equal(1, result.FilesSearched);
        Assert.Equal(5, result.FilesSkipped);

        _options.MaxSearchedDocumentBytes = long.MaxValue;
        var broken = await _skill.SearchAsync("docs", "bomba", filePattern: "roto.pdf", cancellationToken: Ct);
        Assert.Equal(1, broken.FilesSkipped);
    }

    [Fact]
    public async Task A_bmp_is_sent_as_png_and_a_big_image_is_scaled_down()
    {
        var bmp = await _skill.ViewImageAsync("docs", "plano.bmp", Ct);
        var bmpData = Assert.Single(bmp.OfType<DataContent>());
        Assert.Equal("image/png", bmpData.MediaType);
        Assert.Equal((2, 1), Size(bmpData));

        var wide = await _skill.ViewImageAsync("docs", "panoramica.png", Ct);
        var wideData = Assert.Single(wide.OfType<DataContent>());
        Assert.Equal("image/png", wideData.MediaType);
        Assert.Equal((1568, 523), Size(wideData));
        Assert.Contains("reducida", Assert.Single(wide.OfType<TextContent>()).Text, StringComparison.Ordinal);

        // An image that already fits goes byte for byte.
        var small = await _skill.ViewImageAsync("docs", "foto.png", Ct);
        Assert.Equal(Png, Assert.Single(small.OfType<DataContent>()).Data.ToArray());
    }

    [Fact]
    public async Task A_pdf_page_is_shown_as_an_image()
    {
        var page = await _skill.ViewPdfPageAsync("docs", "manual.pdf", page: 2, Ct);

        var data = Assert.Single(page.OfType<DataContent>());
        Assert.Equal("image/png", data.MediaType);
        var (width, height) = Size(data);
        Assert.Equal(1568, height);
        Assert.InRange(width, 1100, 1120); // A4 portrait.
        Assert.StartsWith("Página 2 de 3", Assert.Single(page.OfType<TextContent>()).Text, StringComparison.Ordinal);

        var beyond = await Assert.ThrowsAsync<ToolException>(() => _skill.ViewPdfPageAsync("docs", "manual.pdf", page: 4, Ct));
        Assert.Equal("invalid_argument", beyond.Code);

        var notPdf = await Assert.ThrowsAsync<ToolException>(() => _skill.ViewPdfPageAsync("docs", "foto.png", cancellationToken: Ct));
        Assert.Contains("file_view_image", notPdf.Message, StringComparison.Ordinal);
    }

    private static (int Width, int Height) Size(DataContent content)
    {
        using var bitmap = SKBitmap.Decode(content.Data.ToArray());
        return (bitmap.Width, bitmap.Height);
    }

    private static byte[] CreatePng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>A 2x1 24-bit BMP, written by hand: SkiaSharp does not encode BMP.</summary>
    private static byte[] CreateBmp()
    {
        byte[] pixels = [0, 0, 255, 0, 255, 0, 0, 0]; // Red and green (BGR), padded to 4 bytes.
        var file = new byte[54 + pixels.Length];
        "BM"u8.CopyTo(file);
        BitConverter.TryWriteBytes(file.AsSpan(2), file.Length);
        BitConverter.TryWriteBytes(file.AsSpan(10), 54);
        BitConverter.TryWriteBytes(file.AsSpan(14), 40);
        BitConverter.TryWriteBytes(file.AsSpan(18), 2);
        BitConverter.TryWriteBytes(file.AsSpan(22), 1);
        BitConverter.TryWriteBytes(file.AsSpan(26), (short)1);
        BitConverter.TryWriteBytes(file.AsSpan(28), (short)24);
        BitConverter.TryWriteBytes(file.AsSpan(34), pixels.Length);
        pixels.CopyTo(file, 54);
        return file;
    }

    private static void CreateWord(string path)
    {
        using var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = document.AddMainDocumentPart();
        main.AddNewPart<StyleDefinitionsPart>().Styles = new W.Styles(
            new W.Style(new W.StyleName { Val = "Normal" }) { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true },
            new W.Style(new W.StyleName { Val = "heading 1" }) { Type = W.StyleValues.Paragraph, StyleId = "Ttulo1" });

        main.Document = new W.Document(new W.Body(
            new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Ttulo1" }), new W.Run(new W.Text("Procedimiento de engrase"))),
            new W.Paragraph(),
            new W.Paragraph(new W.Run(new W.Text("Engrasar la BOMBA-12"), new W.TabChar(), new W.Text("cada 500 h"))),
            new W.Paragraph(
                new W.Run(new W.Text("Visible")),
                new W.DeletedRun(new W.Run(new W.DeletedText("borrado")))),
            new W.Paragraph(
                new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = 0 }, new W.NumberingId { Val = 1 })),
                new W.Run(new W.Text("Revisar juntas"))),
            new W.Table(
                new W.TableRow(Cell("Equipo"), Cell("Horas")),
                new W.TableRow(Cell("BOMBA-12"), Cell("500"))),
            new W.SdtBlock(new W.SdtContentBlock(new W.Paragraph(new W.Run(new W.Text("Dentro de un control")))))));

        static W.TableCell Cell(string text) => new(new W.Paragraph(new W.Run(new W.Text(text))));
    }

    private static byte[] CreatePdf(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages)
        {
            builder.AddPage(PageSize.A4).AddText(text, 12, new PdfPoint(50, 750), font);
        }

        return builder.Build();
    }

    private sealed class ListSink(List<AuditRecord> records) : IAuditSink
    {
        public ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            records.Add(record);
            return ValueTask.CompletedTask;
        }
    }
}
