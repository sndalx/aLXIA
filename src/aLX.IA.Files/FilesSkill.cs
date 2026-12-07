using System.ComponentModel;
using System.Text;

namespace aLX.IA.Files;

/// <summary>
/// Read-only access to files under the allowed roots: list a folder, read a text file and search
/// text. It does not know about models; the catalog of <c>aLX.IA</c> governs every call.
/// </summary>
public sealed partial class FilesSkill
{
    private const int BinaryProbeBytes = 4096;

    private readonly FilesSkillOptions _options;
    private readonly Dictionary<string, FileRoot> _roots;

    public FilesSkill(FilesSkillOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Targets.Count == 0)
        {
            throw new ArgumentException("At least one file target is required.", nameof(options));
        }

        _options = options;
        _roots = options.Targets.ToDictionary(
            target => target.Key,
            target => new FileRoot(target.Key, target.Value.Root, options.DeniedNames, target.Value.IgnoredNames ?? options.IgnoredNames),
            StringComparer.OrdinalIgnoreCase);
    }

    [Tool("file_list_targets", ToolEffect.Read)]
    [Description("Lista los destinos de ficheros disponibles (alias, descripción y, si los hay, los nombres que omite). Úsala primero si no conoces el alias.")]
    public FileTargetList ListTargets() =>
        new([.. _options.Targets
            .OrderBy(target => target.Key, StringComparer.OrdinalIgnoreCase)
            .Select(target => new FileTargetInfo(
                target.Key,
                target.Value.Description,
                (target.Value.IgnoredNames ?? _options.IgnoredNames) is { Count: > 0 } ignored ? [.. ignored] : null))]);

    [Tool("file_list", ToolEffect.Read)]
    [Description("Lista las carpetas y ficheros de una carpeta de un destino. No es recursiva.")]
    public FileListing List(
        [Description("Alias del destino.")] string target,
        [Description("Carpeta relativa al destino, con '/'. Vacío para la raíz.")] string path = "",
        [Description("Si es true, incluye también los nombres que el destino tiene configurados para omitir (ver file_list_targets).")] bool includeIgnored = false)
    {
        var root = GetRoot(target);
        var directory = new DirectoryInfo(root.Resolve(path));
        if (!directory.Exists)
        {
            throw NotFound(path, File.Exists(directory.FullName) ? "not_a_directory" : "not_found");
        }

        var entries = directory
            .EnumerateFileSystemInfos()
            .Where(entry => root.IsVisible(entry, includeIgnored))
            .OrderBy(entry => entry is FileInfo)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Take(_options.MaxEntries + 1)
            .Select(entry => new FileEntry(
                entry.Name,
                entry is DirectoryInfo ? "dir" : "file",
                (entry as FileInfo)?.Length,
                new DateTimeOffset(entry.LastWriteTimeUtc, TimeSpan.Zero)))
            .ToList();

        var truncated = entries.Count > _options.MaxEntries;
        if (truncated)
        {
            entries.RemoveAt(entries.Count - 1);
        }

        return new FileListing(target, root.Display(directory.FullName), entries, truncated);
    }

    [Tool("file_tree", ToolEffect.Read)]
    [Description("Recorre una carpeta de un destino con todas sus subcarpetas en una sola llamada. Devuelve las rutas de los ficheros y un recuento de ficheros y bytes por extensión. Úsala para ver la estructura completa o hacer estadísticas, en vez de listar carpeta a carpeta.")]
    public FileTree Tree(
        [Description("Alias del destino.")] string target,
        [Description("Carpeta relativa al destino, con '/'. Vacío para todo el destino.")] string path = "",
        [Description("Si es true, incluye también los nombres que el destino tiene configurados para omitir (ver file_list_targets).")] bool includeIgnored = false)
    {
        var root = GetRoot(target);
        var start = new DirectoryInfo(root.Resolve(path));
        if (!start.Exists)
        {
            throw NotFound(path, File.Exists(start.FullName) ? "not_a_directory" : "not_found");
        }

        var files = new List<string>();
        var extensions = new Dictionary<string, (int Files, long Bytes)>(StringComparer.Ordinal);
        var fileCount = 0;
        long totalBytes = 0;
        var scanComplete = true;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(start);

        while (pending.Count > 0 && scanComplete)
        {
            var directory = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = [.. directory.EnumerateFileSystemInfos().Where(entry => root.IsVisible(entry, includeIgnored))];
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var subdirectory in entries.OfType<DirectoryInfo>().OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                pending.Push(subdirectory);
            }

            foreach (var file in entries.OfType<FileInfo>().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (fileCount == _options.MaxTreeScannedFiles)
                {
                    scanComplete = false;
                    break;
                }

                fileCount++;
                totalBytes += file.Length;

                var extension = file.Extension.ToLowerInvariant();
                var count = extensions.GetValueOrDefault(extension);
                extensions[extension] = (count.Files + 1, count.Bytes + file.Length);

                if (files.Count < _options.MaxTreeFiles)
                {
                    files.Add(root.Display(file.FullName));
                }
            }
        }

        return new FileTree(
            target,
            root.Display(start.FullName),
            files,
            fileCount,
            totalBytes,
            [.. extensions
                .OrderByDescending(e => e.Value.Files)
                .ThenBy(e => e.Key, StringComparer.Ordinal)
                .Select(e => new ExtensionCount(e.Key, e.Value.Files, e.Value.Bytes))],
            Truncated: files.Count < fileCount || !scanComplete,
            ScanComplete: scanComplete);
    }

    [Tool("file_read", ToolEffect.Read)]
    [Description("Lee un fichero de texto de un destino. Devuelve un tramo de líneas; si 'truncated' es true, sigue pidiendo desde 'nextLine'.")]
    public async Task<FileContent> ReadAsync(
        [Description("Alias del destino.")] string target,
        [Description("Fichero relativo al destino, con '/'.")] string path,
        [Description("Primera línea a leer, empezando en 1.")] int startLine = 1,
        [Description("Número máximo de líneas a leer.")] int maxLines = 200,
        CancellationToken cancellationToken = default)
    {
        var root = GetRoot(target);
        var fullPath = root.Resolve(path);
        if (!File.Exists(fullPath))
        {
            throw NotFound(path, Directory.Exists(fullPath) ? "not_a_file" : "not_found");
        }

        if (startLine < 1)
        {
            throw new ToolException("invalid_argument", "startLine must be 1 or greater.");
        }

        var lineLimit = Math.Clamp(maxLines, 1, _options.MaxReadLines);

        await using var stream = OpenRead(fullPath);
        if (await IsBinaryAsync(stream, cancellationToken).ConfigureAwait(false))
        {
            throw new ToolException("binary_file", BinaryMessage(path, await FileFormats.DetectAsync(stream, cancellationToken).ConfigureAwait(false)));
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = new StringBuilder();
        var budget = _options.MaxReadBytes;
        var lineNumber = 0;
        var lineCount = 0;
        var truncated = false;

        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            lineNumber++;
            if (lineNumber < startLine)
            {
                continue;
            }

            if (lineCount == lineLimit)
            {
                truncated = true;
                break;
            }

            var size = Encoding.UTF8.GetByteCount(line) + 1;
            if (size > budget)
            {
                truncated = true;
                if (lineCount == 0)
                {
                    // A single line longer than the whole budget: return what fits rather than nothing.
                    text.Append(line.AsSpan(0, Math.Min(line.Length, budget / 4))).Append('\n');
                    lineCount = 1;
                    lineNumber++;
                }

                break;
            }

            text.Append(line).Append('\n');
            budget -= size;
            lineCount++;
        }

        return new FileContent(
            target,
            root.Display(fullPath),
            startLine,
            lineCount,
            truncated,
            truncated ? startLine + lineCount : null,
            text.ToString());
    }

    [Tool("file_search", ToolEffect.Read)]
    [Description("Busca un texto literal (sin distinguir mayúsculas) en una carpeta de un destino y sus subcarpetas: en los ficheros de texto y dentro de PDF, Excel y Word. Cada coincidencia trae dónde está: 'line' en un fichero de texto, 'page' en un PDF, 'cell' en un Excel o 'block' en un Word (el número que usa file_read_word). 'filesSkipped' cuenta los ficheros que no se pudieron buscar (demasiado grandes, protegidos o dañados).")]
    public async Task<FileSearchResult> SearchAsync(
        [Description("Alias del destino.")] string target,
        [Description("Texto a buscar, literal.")] string text,
        [Description("Carpeta relativa al destino donde buscar. Vacío para todo el destino.")] string path = "",
        [Description("Patrón de nombre de fichero con * y ?, por ejemplo *.md. Por defecto, todos.")] string filePattern = "*",
        [Description("Si es true, incluye también los nombres que el destino tiene configurados para omitir (ver file_list_targets).")] bool includeIgnored = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new ToolException("invalid_argument", "text must not be empty.");
        }

        var root = GetRoot(target);
        var start = new DirectoryInfo(root.Resolve(path));
        if (!start.Exists)
        {
            throw NotFound(path, "not_found");
        }

        var matches = new List<FileMatch>();
        var filesOpened = 0;
        var filesSearched = 0;
        var filesSkipped = 0;
        var truncated = false;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(start);

        while (pending.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directory = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = [.. directory.EnumerateFileSystemInfos().Where(entry => root.IsVisible(entry, includeIgnored))];
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var subdirectory in entries.OfType<DirectoryInfo>().OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                pending.Push(subdirectory);
            }

            foreach (var file in entries.OfType<FileInfo>().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (!System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(filePattern, file.Name, ignoreCase: true))
                {
                    continue;
                }

                if (filesOpened == _options.MaxSearchedFiles)
                {
                    truncated = true;
                    break;
                }

                filesOpened++;
                var outcome = await SearchFileAsync(root, file, text, matches, cancellationToken).ConfigureAwait(false);
                switch (outcome)
                {
                    case SearchOutcome.Searched:
                        filesSearched++;
                        break;
                    case SearchOutcome.Skipped:
                        filesSkipped++;
                        break;
                    case SearchOutcome.MatchLimit:
                        filesSearched++;
                        truncated = true;
                        break;
                }

                if (truncated)
                {
                    break;
                }
            }
        }

        return new FileSearchResult(target, root.Display(start.FullName), matches, filesSearched, filesSkipped, truncated);
    }

    private enum SearchOutcome
    {
        /// <summary>A file with no text to search, such as an image.</summary>
        NoText,
        Searched,

        /// <summary>A file that may hold text but was not searched: too large, protected or unreadable.</summary>
        Skipped,

        /// <summary>The match limit was reached in this file.</summary>
        MatchLimit,
    }

    /// <summary>Adds the matches of one file: a text file by lines, a document by page, cell or block.</summary>
    private async Task<SearchOutcome> SearchFileAsync(
        FileRoot root,
        FileInfo file,
        string text,
        List<FileMatch> matches,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = OpenRead(file.FullName);
            var display = root.Display(file.FullName);

            // The format comes first: a PDF can look like text to the binary probe.
            var format = await FileFormats.DetectAsync(stream, cancellationToken).ConfigureAwait(false);
            if (format is FileFormat.Pdf or FileFormat.Spreadsheet or FileFormat.WordDocument)
            {
                if (file.Length > _options.MaxSearchedDocumentBytes)
                {
                    return SearchOutcome.Skipped;
                }

                foreach (var (where, content) in DocumentText(format, stream, display, cancellationToken))
                {
                    if (!TryAddMatch(matches, where, content, text))
                    {
                        return SearchOutcome.MatchLimit;
                    }
                }

                return SearchOutcome.Searched;
            }

            if (format != FileFormat.Unknown || await IsBinaryAsync(stream, cancellationToken).ConfigureAwait(false))
            {
                return SearchOutcome.NoText;
            }

            if (file.Length > _options.MaxSearchedFileBytes)
            {
                return SearchOutcome.Skipped;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var lineNumber = 0;

            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                lineNumber++;
                if (!TryAddMatch(matches, new FileMatch(display, "", Line: lineNumber), line, text))
                {
                    return SearchOutcome.MatchLimit;
                }
            }

            return SearchOutcome.Searched;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A file that cannot be opened or parsed (locked, protected, damaged) is counted and skipped;
            // the search goes on.
            return SearchOutcome.Skipped;
        }
    }

    /// <summary>Adds a match if <paramref name="content"/> has the text. Returns false when the match limit was reached.</summary>
    private bool TryAddMatch(List<FileMatch> matches, FileMatch where, string content, string text)
    {
        var index = content.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return true;
        }

        if (matches.Count == _options.MaxMatches)
        {
            return false;
        }

        // A document block can span lines; the excerpt is one line.
        var flat = content.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        matches.Add(where with { Text = Excerpt(flat, index, text.Length) });
        return true;
    }

    private string Excerpt(string line, int matchIndex, int matchLength)
    {
        var max = _options.MaxMatchLineLength;
        var trimmed = line.Trim();
        if (trimmed.Length <= max)
        {
            return trimmed;
        }

        var start = Math.Clamp(matchIndex - ((max - matchLength) / 2), 0, Math.Max(0, line.Length - max));
        return string.Concat(start > 0 ? "…" : "", line.AsSpan(start, Math.Min(max, line.Length - start)), "…");
    }

    private FileRoot GetRoot(string target) =>
        target is not null && _roots.TryGetValue(target.Trim(), out var root)
            ? root
            : throw new ToolException(
                "unknown_target",
                $"There is no file target '{target}'. Available: {string.Join(", ", _roots.Keys.Order(StringComparer.OrdinalIgnoreCase))}.");

    private static ToolException NotFound(string path, string code) => new(code, code switch
    {
        "not_a_directory" => $"'{path}' is a file, not a folder.",
        "not_a_file" => $"'{path}' is a folder, not a file.",
        _ => $"'{path}' does not exist in the target.",
    });

    private static FileStream OpenRead(string fullPath) => new(
        fullPath,
        FileMode.Open,
        FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete,
        bufferSize: 16 * 1024,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task<bool> IsBinaryAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[BinaryProbeBytes];
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        stream.Position = 0;

        // UTF-16 text has NUL bytes too; its byte order mark tells it apart.
        var probe = buffer.AsSpan(0, read);
        var utf16 = probe.StartsWith<byte>([0xFF, 0xFE]) || probe.StartsWith<byte>([0xFE, 0xFF]);
        return !utf16 && probe.Contains((byte)0);
    }
}
