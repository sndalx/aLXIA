namespace aLX.IA.Files;

/// <summary>A folder the model may read, known to it only by its alias.</summary>
public sealed class FileTarget
{
    /// <summary>Absolute path of the root folder. The model never sees it.</summary>
    public required string Root { get; set; }

    /// <summary>What the folder contains, shown to the model by <c>file_list_targets</c>.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// Names this target leaves out of listings, trees and searches. Null uses
    /// <see cref="FilesSkillOptions.IgnoredNames"/>; an empty list ignores nothing.
    /// </summary>
    public List<string>? IgnoredNames { get; set; }
}

public sealed class FilesSkillOptions
{
    /// <summary>The allowed roots, by alias. Anything outside them does not exist for the model.</summary>
    public Dictionary<string, FileTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Names that are never listed, read or searched, wherever they are. Simple patterns with
    /// <c>*</c> and <c>?</c>, matched against each segment of the path.
    /// </summary>
    public List<string> DeniedNames { get; } =
    [
        ".git", ".ssh", ".env", ".env.*", "*.pfx", "*.p12", "*.key", "*.pem", "*.kdbx",
        "id_rsa*", "id_ed25519*", "secrets.json", "appsettings.*.json",
    ];

    /// <summary>
    /// Names left out of listings, trees and searches because they are noise for a model (build
    /// output, caches). Unlike <see cref="DeniedNames"/>, they can still be opened by exact path,
    /// and a call can include them with <c>includeIgnored</c>. A target can replace this list.
    /// </summary>
    public List<string> IgnoredNames { get; } =
    [
        "bin", "obj", "node_modules", "packages", "TestResults", ".vs", ".idea", ".vscode", "__pycache__",
    ];

    /// <summary>Most file paths one <c>file_tree</c> call lists. The counts cover every file scanned.</summary>
    public int MaxTreeFiles { get; set; } = 300;

    /// <summary>Most files one <c>file_tree</c> call scans.</summary>
    public int MaxTreeScannedFiles { get; set; } = 20_000;

    /// <summary>Most entries one <c>file_list</c> call returns.</summary>
    public int MaxEntries { get; set; } = 200;

    /// <summary>Most text, in UTF-8 bytes, one <c>file_read</c> call returns.</summary>
    public int MaxReadBytes { get; set; } = 32 * 1024;

    /// <summary>Most lines one <c>file_read</c> call returns.</summary>
    public int MaxReadLines { get; set; } = 400;

    /// <summary>Most matches one <c>file_search</c> call returns.</summary>
    public int MaxMatches { get; set; } = 50;

    /// <summary>Most files one <c>file_search</c> call opens.</summary>
    public int MaxSearchedFiles { get; set; } = 2_000;

    /// <summary>Files bigger than this are skipped by <c>file_search</c>.</summary>
    public long MaxSearchedFileBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>Longest line fragment returned for a match.</summary>
    public int MaxMatchLineLength { get; set; } = 240;
}
