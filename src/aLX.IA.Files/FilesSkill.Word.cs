using System.ComponentModel;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace aLX.IA.Files;

/// <summary>Reading Word documents.</summary>
public sealed partial class FilesSkill
{
    [Tool("file_read_word", ToolEffect.Read)]
    [Description("Lee el texto de un documento de Word (.docx o .docm) de un destino, por bloques en orden: párrafos, elementos de lista y filas de tabla (celdas separadas por ' | '). 'style' es el estilo del párrafo, por ejemplo 'heading 1' para un título. Con headingsOnly=true devuelve solo los títulos, con su número de bloque: úsalo para ver el índice de un documento largo antes de leer una parte. Si 'truncated' es true, sigue pidiendo desde 'nextBlock'. No lee encabezados, pies de página, notas ni comentarios.")]
    public async Task<WordContent> ReadWordAsync(
        [Description("Alias del destino.")] string target,
        [Description("Fichero de Word relativo al destino, con '/'.")] string path,
        [Description("Primer bloque a leer, empezando en 1.")] int firstBlock = 1,
        [Description("Número máximo de bloques a leer.")] int maxBlocks = 200,
        [Description("Si es true, devuelve solo los títulos (estilos 'heading N', 'Title' y 'Subtitle').")] bool headingsOnly = false,
        CancellationToken cancellationToken = default)
    {
        var (root, fullPath, stream) = await OpenDocumentAsync(target, path, FileFormat.WordDocument, cancellationToken).ConfigureAwait(false);
        await using var _ = stream;

        if (firstBlock < 1)
        {
            throw new ToolException("invalid_argument", "firstBlock must be 1 or greater.");
        }

        var blockLimit = Math.Clamp(maxBlocks, 1, _options.MaxWordBlocks);
        var budget = _options.MaxReadBytes;
        var blocks = new List<WordBlock>();
        var blockCount = 0;
        int? nextBlock = null;

        foreach (var block in ReadWordBlocks(stream, path, cancellationToken))
        {
            blockCount++;
            if (blockCount < firstBlock || nextBlock is not null || (headingsOnly && !IsHeading(block.Style)))
            {
                continue;
            }

            // Each block costs its text plus the JSON around it.
            var size = Encoding.UTF8.GetByteCount(block.Text) + (block.Style?.Length ?? 0) + 48;
            if (blocks.Count == blockLimit || (size > budget && blocks.Count > 0))
            {
                // Keep counting so the model knows how long the document is.
                nextBlock = block.Block;
                continue;
            }

            blocks.Add(block);
            budget -= size;
        }

        var truncated = nextBlock is not null;

        if (firstBlock > Math.Max(blockCount, 1))
        {
            throw new ToolException("invalid_argument", $"The document has {blockCount} blocks.");
        }

        return new WordContent(
            target,
            root.Display(fullPath),
            blockCount,
            blocks,
            truncated,
            nextBlock);
    }

    private static bool IsHeading(string? style) =>
        style is not null
        && (style.StartsWith("heading", StringComparison.OrdinalIgnoreCase)
            || style.Equals("Title", StringComparison.OrdinalIgnoreCase)
            || style.Equals("Subtitle", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The blocks of the document body in reading order, numbered from 1. Empty paragraphs are left
    /// out, so <c>file_read_word</c> and <c>file_search</c> number the same way.
    /// </summary>
    private static IEnumerable<WordBlock> ReadWordBlocks(Stream stream, string path, CancellationToken cancellationToken)
    {
        WordprocessingDocument document;
        W.Body? body;
        Dictionary<string, string> styles;
        try
        {
            document = WordprocessingDocument.Open(stream, isEditable: false);
            body = document.MainDocumentPart?.Document?.Body;
            styles = ReadStyleNames(document.MainDocumentPart);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ToolException("unreadable_file", $"'{path}' could not be read as a Word document.");
        }

        using (document)
        {
            if (body is null)
            {
                yield break;
            }

            var number = 0;
            foreach (var element in BlockElements(body))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (element is W.Paragraph paragraph)
                {
                    var text = ParagraphText(paragraph).Trim();
                    if (text.Length == 0)
                    {
                        continue;
                    }

                    var properties = paragraph.ParagraphProperties;
                    var styleId = properties?.ParagraphStyleId?.Val?.Value;
                    var style = styleId is not null && styles.TryGetValue(styleId, out var name) ? name : null;
                    var kind = properties?.NumberingProperties is not null ? "list_item" : "paragraph";
                    yield return new WordBlock(++number, kind, text, style);
                }
                else if (element is W.TableRow row)
                {
                    var cells = row.Elements<W.TableCell>()
                        .Select(cell => string.Join(" ", cell.Descendants<W.Paragraph>().Select(p => ParagraphText(p).Trim()).Where(t => t.Length > 0)))
                        .ToList();

                    if (cells.Exists(c => c.Length > 0))
                    {
                        yield return new WordBlock(++number, "table_row", string.Join(" | ", cells), Style: null);
                    }
                }
            }
        }
    }

    /// <summary>Paragraphs and table rows, looking inside content controls.</summary>
    private static IEnumerable<OpenXmlElement> BlockElements(OpenXmlElement container)
    {
        foreach (var child in container.ChildElements)
        {
            switch (child)
            {
                case W.Paragraph or W.TableRow:
                    yield return child;
                    break;

                case W.Table or W.SdtBlock or W.SdtContentBlock or W.CustomXmlBlock or W.SdtRow or W.SdtContentRow or W.CustomXmlRow:
                    foreach (var inner in BlockElements(child))
                    {
                        yield return inner;
                    }

                    break;
            }
        }
    }

    /// <summary>The visible text of a paragraph: deleted revisions and field codes are not text.</summary>
    private static string ParagraphText(W.Paragraph paragraph)
    {
        var text = new StringBuilder();
        foreach (var element in paragraph.Descendants())
        {
            switch (element)
            {
                case W.Text run:
                    text.Append(run.Text);
                    break;
                case W.TabChar:
                    text.Append('\t');
                    break;
                case W.Break or W.CarriageReturn:
                    text.Append('\n');
                    break;
                case W.NoBreakHyphen:
                    text.Append('-');
                    break;
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// Style id to style name. Built-in styles keep their English name (<c>heading 1</c>) whatever the
    /// language of Word, which makes them easier for a model to read than the id. The default
    /// paragraph style is left out.
    /// </summary>
    private static Dictionary<string, string> ReadStyleNames(MainDocumentPart? part)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var style in part?.StyleDefinitionsPart?.Styles?.Elements<W.Style>() ?? [])
        {
            if (style.StyleId?.Value is { } id && style.StyleName?.Val?.Value is { } name && style.Default?.Value != true)
            {
                names[id] = name;
            }
        }

        return names;
    }
}
