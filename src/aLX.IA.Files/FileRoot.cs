using System.IO.Enumeration;

namespace aLX.IA.Files;

/// <summary>
/// Resolves the paths the model sends against one allowed root, and refuses anything that would
/// leave it: absolute paths, <c>..</c>, links and denied names (ADR-0003).
/// </summary>
internal sealed class FileRoot
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly char[] Separators = ['/', '\\'];

    private readonly string _root;
    private readonly IReadOnlyList<string> _deniedNames;
    private readonly IReadOnlyList<string> _ignoredNames;

    public FileRoot(string alias, string root, IReadOnlyList<string> deniedNames, IReadOnlyList<string> ignoredNames)
    {
        if (!Path.IsPathFullyQualified(root))
        {
            throw new ArgumentException($"The root of file target '{alias}' must be an absolute path.");
        }

        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(_root))
        {
            throw new ArgumentException($"The root of file target '{alias}' does not exist.");
        }

        _deniedNames = deniedNames;
        _ignoredNames = ignoredNames;
    }

    /// <summary>Returns the full path for a path relative to the root, or throws a <see cref="ToolException"/>.</summary>
    public string Resolve(string? relativePath)
    {
        var segments = Split(relativePath);
        var current = _root;

        foreach (var segment in segments)
        {
            if (IsDenied(segment))
            {
                throw new ToolException("access_denied", $"'{segment}' is not readable.");
            }

            current = Path.Combine(current, segment);

            // No link is followed, wherever it points: it is the simplest rule that cannot be tricked.
            if (TryGetInfo(current) is { } info && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new ToolException("access_denied", $"'{segment}' is a link and links are not followed.");
            }
        }

        var full = Path.GetFullPath(current);
        if (!IsInsideRoot(full))
        {
            throw new ToolException("invalid_path", "The path leaves the target.");
        }

        return full;
    }

    /// <summary>The path as the model sees it: relative to the root, with forward slashes.</summary>
    public string Display(string fullPath)
    {
        var relative = Path.GetRelativePath(_root, fullPath);
        return relative == "." ? "" : relative.Replace('\\', '/');
    }

    public bool IsDenied(string name) => Matches(_deniedNames, name);

    private static bool Matches(IReadOnlyList<string> patterns, string name)
    {
        foreach (var pattern in patterns)
        {
            if (FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True for an entry that is listed and searched: not a link, not a denied name and not an
    /// ignored one (build output and the like, which can still be opened by its exact path).
    /// </summary>
    public bool IsVisible(FileSystemInfo entry, bool includeIgnored) =>
        !entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
        && !IsDenied(entry.Name)
        && (includeIgnored || !Matches(_ignoredNames, entry.Name));

    private static string[] Split(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Trim() is "." or "/" or "\\")
        {
            return [];
        }

        var path = relativePath.Trim();
        if (Path.IsPathRooted(path) || path.StartsWith('~'))
        {
            throw new ToolException("invalid_path", "The path must be relative to the target.");
        }

        var segments = path.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment is "." or ".."
                || segment.Contains(':')
                || segment.AsSpan().IndexOfAnyInRange('\0', '\u001f') >= 0
                || segment.EndsWith('.')
                || segment.EndsWith(' '))
            {
                throw new ToolException("invalid_path", $"'{segment}' is not a valid path segment.");
            }
        }

        return segments;
    }

    private bool IsInsideRoot(string fullPath) =>
        fullPath.Equals(_root, PathComparison)
        || (fullPath.StartsWith(_root, PathComparison) && fullPath[_root.Length] == Path.DirectorySeparatorChar);

    private static FileSystemInfo? TryGetInfo(string path)
    {
        FileSystemInfo info = new FileInfo(path);
        if (info.Exists)
        {
            return info;
        }

        info = new DirectoryInfo(path);
        return info.Exists ? info : null;
    }
}
