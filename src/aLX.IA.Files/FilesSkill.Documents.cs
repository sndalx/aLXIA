using System.ComponentModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using ExcelDataReader;
using Microsoft.Extensions.AI;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace aLX.IA.Files;

/// <summary>Reading PDF documents, spreadsheets and images, and the text of documents for the search.</summary>
public sealed partial class FilesSkill
{
    static FilesSkill()
    {
        // The old .xls format uses Windows code pages, which .NET does not load by default.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Tool("file_read_pdf", ToolEffect.Read)]
    [Description("Extrae el texto de un PDF de un destino, por páginas. Si 'truncated' es true, sigue pidiendo desde 'nextPage'. Una página con hasText=false no tiene capa de texto (por ejemplo, un escaneo): mírala con file_view_pdf_page.")]
    public async Task<PdfContent> ReadPdfAsync(
        [Description("Alias del destino.")] string target,
        [Description("Fichero PDF relativo al destino, con '/'.")] string path,
        [Description("Primera página a leer, empezando en 1.")] int firstPage = 1,
        [Description("Número máximo de páginas a leer.")] int maxPages = 10,
        CancellationToken cancellationToken = default)
    {
        var (root, fullPath, stream) = await OpenDocumentAsync(target, path, FileFormat.Pdf, cancellationToken).ConfigureAwait(false);
        await using var _ = stream;

        if (firstPage < 1)
        {
            throw new ToolException("invalid_argument", "firstPage must be 1 or greater.");
        }

        PdfDocument document;
        try
        {
            document = PdfDocument.Open(stream, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new ToolException("encrypted_file", $"'{path}' is password protected.");
        }
        catch (Exception ex) when (ex is not ToolException and not OperationCanceledException)
        {
            throw new ToolException("unreadable_file", $"'{path}' could not be read as a PDF.");
        }

        using (document)
        {
            var pageCount = document.NumberOfPages;
            if (firstPage > pageCount)
            {
                throw new ToolException("invalid_argument", $"The document has {pageCount} pages.");
            }

            var pageLimit = Math.Clamp(maxPages, 1, _options.MaxPdfPages);
            var budget = _options.MaxReadBytes;
            var pages = new List<PdfPageText>();
            var truncated = false;

            for (var number = firstPage; number <= pageCount; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (pages.Count == pageLimit)
                {
                    truncated = true;
                    break;
                }

                var text = ContentOrderTextExtractor.GetText(document.GetPage(number)).Trim();
                var size = Encoding.UTF8.GetByteCount(text);
                if (size > budget)
                {
                    truncated = true;
                    if (pages.Count == 0)
                    {
                        // A single page longer than the whole budget: return what fits rather than nothing.
                        pages.Add(new PdfPageText(number, text[..Math.Min(text.Length, budget / 4)] + "…", HasText: true));
                    }

                    break;
                }

                pages.Add(new PdfPageText(number, text, text.Length > 0));
                budget -= size;
            }

            var next = firstPage + pages.Count;
            return new PdfContent(
                target,
                root.Display(fullPath),
                pageCount,
                pages,
                truncated,
                truncated && next <= pageCount ? next : null);
        }
    }

    [Tool("file_read_sheet", ToolEffect.Read)]
    [Description("Lee una hoja de un libro de Excel (.xlsx, .xlsm, .xlsb o .xls) de un destino. Devuelve la lista de hojas y las filas de la hoja pedida como texto. Si 'truncated' es true, sigue pidiendo desde 'nextRow'.")]
    public async Task<SpreadsheetContent> ReadSheetAsync(
        [Description("Alias del destino.")] string target,
        [Description("Fichero relativo al destino, con '/'.")] string path,
        [Description("Nombre de la hoja. Vacío para la primera.")] string sheet = "",
        [Description("Primera fila a leer, empezando en 1.")] int startRow = 1,
        [Description("Número máximo de filas a leer.")] int maxRows = 100,
        CancellationToken cancellationToken = default)
    {
        var (root, fullPath, stream) = await OpenDocumentAsync(target, path, FileFormat.Spreadsheet, cancellationToken).ConfigureAwait(false);
        await using var _ = stream;

        if (startRow < 1)
        {
            throw new ToolException("invalid_argument", "startRow must be 1 or greater.");
        }

        IExcelDataReader reader;
        try
        {
            reader = ExcelReaderFactory.CreateReader(stream);
        }
        catch (ExcelDataReader.Exceptions.InvalidPasswordException)
        {
            throw new ToolException("encrypted_file", $"'{path}' is password protected.");
        }
        catch (Exception ex) when (ex is not ToolException and not OperationCanceledException)
        {
            throw new ToolException("unreadable_file", $"'{path}' could not be read as a spreadsheet.");
        }

        using (reader)
        {
            var sheets = new List<SheetInfo>();
            var selected = -1;
            do
            {
                if (selected < 0 && (string.IsNullOrWhiteSpace(sheet) || string.Equals(reader.Name, sheet.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    selected = sheets.Count;
                }

                sheets.Add(new SheetInfo(reader.Name, reader.RowCount));
            }
            while (reader.NextResult());

            if (selected < 0)
            {
                throw new ToolException(
                    "unknown_sheet",
                    $"There is no sheet '{sheet}'. Sheets: {string.Join(", ", sheets.Select(s => s.Name))}.");
            }

            reader.Reset();
            for (var i = 0; i < selected; i++)
            {
                reader.NextResult();
            }

            var rowLimit = Math.Clamp(maxRows, 1, _options.MaxSheetRows);
            var budget = _options.MaxReadBytes;
            var rows = new List<SheetRow>();
            var rowNumber = 0;
            var truncated = false;

            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                rowNumber++;
                if (rowNumber < startRow)
                {
                    continue;
                }

                if (rows.Count == rowLimit)
                {
                    truncated = true;
                    break;
                }

                var cells = new List<string>(reader.FieldCount);
                for (var column = 0; column < reader.FieldCount; column++)
                {
                    cells.Add(FormatCell(reader.GetValue(column)));
                }

                while (cells.Count > 0 && cells[^1].Length == 0)
                {
                    cells.RemoveAt(cells.Count - 1);
                }

                // Each cell costs its text plus the quotes and comma of the JSON it becomes.
                var size = cells.Sum(c => Encoding.UTF8.GetByteCount(c) + 3) + 16;
                if (size > budget && rows.Count > 0)
                {
                    truncated = true;
                    break;
                }

                rows.Add(new SheetRow(rowNumber, cells));
                budget -= size;
            }

            return new SpreadsheetContent(
                target,
                root.Display(fullPath),
                sheets,
                sheets[selected].Name,
                rows,
                truncated,
                truncated ? startRow + rows.Count : null);
        }
    }

    [Tool("file_view_image", ToolEffect.Read)]
    [Description("Muestra al modelo una imagen (PNG, JPEG, GIF, WebP o BMP) de un destino, para que pueda verla y describirla. Una imagen grande se reduce antes de enviarla. Requiere un modelo con visión.")]
    public async Task<IList<AIContent>> ViewImageAsync(
        [Description("Alias del destino.")] string target,
        [Description("Imagen relativa al destino, con '/'.")] string path,
        CancellationToken cancellationToken = default)
    {
        var root = GetRoot(target);
        var fullPath = root.Resolve(path);
        if (!File.Exists(fullPath))
        {
            throw NotFound(path, Directory.Exists(fullPath) ? "not_a_file" : "not_found");
        }

        await using var stream = OpenRead(fullPath);
        var format = await FileFormats.DetectAsync(stream, cancellationToken).ConfigureAwait(false);
        if (FileFormats.ImageMediaType(format) is null && format != FileFormat.Bmp)
        {
            throw new ToolException("unsupported_format", BinaryMessage(path, format));
        }

        if (stream.Length > _options.MaxImageFileBytes)
        {
            throw new ToolException(
                "file_too_large",
                $"'{path}' has {stream.Length} bytes and the limit for an image file is {_options.MaxImageFileBytes}.");
        }

        var source = new byte[stream.Length];
        await stream.ReadExactlyAsync(source, cancellationToken).ConfigureAwait(false);

        var image = ImageEncoding.Prepare(source, format, _options.MaxImageDimension, _options.MaxImageBytes)
            ?? throw new ToolException("unreadable_file", $"'{path}' could not be read as an image.");

        var display = root.Display(fullPath);
        var note = image.Resized ? $", reducida desde {source.Length} bytes" : "";
        return ImageResult(
            i => $"Imagen '{display}' ({i.MediaType}, {i.Width}x{i.Height} px, {i.Data.Length} bytes{note}).",
            image,
            Path.GetFileName(display),
            path);
    }

    [Tool("file_view_pdf_page", ToolEffect.Read)]
    [Description("Muestra al modelo una página de un PDF como imagen, para leer páginas escaneadas o sin capa de texto (hasText=false en file_read_pdf), planos y tablas dibujadas. Una página por llamada. Requiere un modelo con visión.")]
    public async Task<IList<AIContent>> ViewPdfPageAsync(
        [Description("Alias del destino.")] string target,
        [Description("Fichero PDF relativo al destino, con '/'.")] string path,
        [Description("Página a ver, empezando en 1.")] int page = 1,
        CancellationToken cancellationToken = default)
    {
        var (root, fullPath, stream) = await OpenDocumentAsync(target, path, FileFormat.Pdf, cancellationToken).ConfigureAwait(false);
        await using var _ = stream;

        if (page < 1)
        {
            throw new ToolException("invalid_argument", "page must be 1 or greater.");
        }

        int pageCount;
        PreparedImage image;
        try
        {
            (pageCount, image) = CanRenderPdf
                ? RenderPdfPage(stream, page, _options.MaxImageDimension, cancellationToken)
                : throw new ToolException("unsupported_platform", "Rendering PDF pages is not available on this system.");
        }
        catch (PDFtoImage.Exceptions.PdfPasswordProtectedException)
        {
            throw new ToolException("encrypted_file", $"'{path}' is password protected.");
        }
        catch (Exception ex) when (ex is not ToolException and not OperationCanceledException)
        {
            throw new ToolException("unreadable_file", $"Page {page} of '{path}' could not be rendered.");
        }

        var display = root.Display(fullPath);
        return ImageResult(
            i => $"Página {page} de {pageCount} de '{display}' ({i.MediaType}, {i.Width}x{i.Height} px, {i.Data.Length} bytes).",
            image,
            $"{Path.GetFileNameWithoutExtension(display)}-p{page}.png",
            path);
    }

    /// <summary>PDFium ships native builds for these systems only.</summary>
    [SupportedOSPlatformGuard("windows")]
    [SupportedOSPlatformGuard("linux")]
    [SupportedOSPlatformGuard("macos")]
    private static bool CanRenderPdf => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    private static (int PageCount, PreparedImage Image) RenderPdfPage(Stream stream, int page, int maxDimension, CancellationToken cancellationToken)
    {
        var pageCount = PDFtoImage.Conversion.GetPageCount(stream, leaveOpen: true);
        if (page > pageCount)
        {
            throw new ToolException("invalid_argument", $"The document has {pageCount} pages.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // The longest side of the page gets the limit, so the text is as large as it can be.
        stream.Position = 0;
        var size = PDFtoImage.Conversion.GetPageSize(stream, page - 1, leaveOpen: true);
        var options = new PDFtoImage.RenderOptions(
            Width: size.Width >= size.Height ? maxDimension : null,
            Height: size.Width >= size.Height ? null : maxDimension,
            WithAspectRatio: true,
            WithAnnotations: true,
            BackgroundColor: SkiaSharp.SKColors.White);

        stream.Position = 0;
        using var bitmap = PDFtoImage.Conversion.ToImage(stream, page - 1, leaveOpen: true, password: null, options);
        return (pageCount, ImageEncoding.Encode(bitmap, maxDimension, preferJpeg: false));
    }

    /// <summary>A text line that says what the image is, then the image, within the byte limit.</summary>
    private List<AIContent> ImageResult(Func<PreparedImage, string> caption, PreparedImage image, string name, string path)
    {
        if (image.Data.Length > _options.MaxImageBytes && image.MediaType != "image/jpeg")
        {
            image = ImageEncoding.AsJpeg(image);
        }

        if (image.Data.Length > _options.MaxImageBytes)
        {
            throw new ToolException(
                "file_too_large",
                $"The image of '{path}' has {image.Data.Length} bytes even reduced, and the limit is {_options.MaxImageBytes}.");
        }

        return
        [
            new TextContent(caption(image)),
            new DataContent(image.Data, image.MediaType) { Name = name },
        ];
    }

    private async Task<(FileRoot Root, string FullPath, FileStream Stream)> OpenDocumentAsync(
        string target,
        string path,
        FileFormat expected,
        CancellationToken cancellationToken)
    {
        var root = GetRoot(target);
        var fullPath = root.Resolve(path);
        if (!File.Exists(fullPath))
        {
            throw NotFound(path, Directory.Exists(fullPath) ? "not_a_file" : "not_found");
        }

        var stream = OpenRead(fullPath);
        try
        {
            var format = await FileFormats.DetectAsync(stream, cancellationToken).ConfigureAwait(false);
            if (format != expected)
            {
                throw new ToolException("unsupported_format", BinaryMessage(path, format, isText: format == FileFormat.Unknown && !await IsBinaryAsync(stream, cancellationToken).ConfigureAwait(false)));
            }

            return (root, fullPath, stream);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>What a file is and which tool reads it, so the model can correct its call.</summary>
    private static string BinaryMessage(string path, FileFormat format, bool isText = false) => format switch
    {
        FileFormat.Pdf => $"'{path}' is a PDF: use file_read_pdf.",
        FileFormat.Spreadsheet => $"'{path}' is a spreadsheet: use file_read_sheet.",
        FileFormat.Png or FileFormat.Jpeg or FileFormat.Gif or FileFormat.Webp or FileFormat.Bmp => $"'{path}' is an image: use file_view_image.",
        FileFormat.Tiff => $"'{path}' is a TIFF image, which no tool reads.",
        FileFormat.WordDocument => $"'{path}' is a Word document: use file_read_word.",
        _ when isText => $"'{path}' is a text file: use file_read.",
        _ => $"'{path}' is a binary file in a format no tool reads.",
    };

    /// <summary>
    /// The searchable text of a document, piece by piece, with where each piece is: the lines of
    /// each PDF page, each non-empty spreadsheet cell, or each Word block. Errors (a protected or
    /// damaged file) surface while enumerating.
    /// </summary>
    private static IEnumerable<(FileMatch Where, string Text)> DocumentText(
        FileFormat format,
        Stream stream,
        string display,
        CancellationToken cancellationToken) => format switch
        {
            FileFormat.Pdf => PdfText(stream, display, cancellationToken),
            FileFormat.Spreadsheet => SpreadsheetText(stream, display, cancellationToken),
            FileFormat.WordDocument => ReadWordBlocks(stream, display, cancellationToken)
                .Select(block => (new FileMatch(display, "", Block: block.Block), block.Text)),
            _ => [],
        };

    private static IEnumerable<(FileMatch Where, string Text)> PdfText(Stream stream, string display, CancellationToken cancellationToken)
    {
        using var document = PdfDocument.Open(stream, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        for (var number = 1; number <= document.NumberOfPages; number++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var where = new FileMatch(display, "", Page: number);
            foreach (var line in ContentOrderTextExtractor.GetText(document.GetPage(number)).Split('\n'))
            {
                yield return (where, line);
            }
        }
    }

    private static IEnumerable<(FileMatch Where, string Text)> SpreadsheetText(Stream stream, string display, CancellationToken cancellationToken)
    {
        using var reader = ExcelReaderFactory.CreateReader(stream);
        do
        {
            var row = 0;
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                row++;
                for (var column = 0; column < reader.FieldCount; column++)
                {
                    var value = FormatCell(reader.GetValue(column));
                    if (value.Length > 0)
                    {
                        yield return (new FileMatch(display, "", Cell: CellName(reader.Name, column, row)), value);
                    }
                }
            }
        }
        while (reader.NextResult());
    }

    /// <summary>A cell reference as Excel writes it: <c>Hoja1!B12</c>, or <c>'Mi hoja'!B12</c>.</summary>
    internal static string CellName(string sheet, int column, int row)
    {
        var letters = "";
        for (var n = column + 1; n > 0; n = (n - 1) / 26)
        {
            letters = (char)('A' + ((n - 1) % 26)) + letters;
        }

        var plain = sheet.Length > 0 && !char.IsDigit(sheet[0]) && sheet.All(c => char.IsLetterOrDigit(c) || c == '_');
        var name = plain ? sheet : $"'{sheet.Replace("'", "''", StringComparison.Ordinal)}'";
        return $"{name}!{letters}{row}";
    }

    private static string FormatCell(object? value) => value switch
    {
        null or DBNull => "",
        DateTime date => date.TimeOfDay == TimeSpan.Zero
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        bool flag => flag ? "TRUE" : "FALSE",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
