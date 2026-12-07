using System.Diagnostics;
using System.Text.Json;
using aLX.IA.Audit;
using Microsoft.Extensions.AI;

namespace aLX.IA.Files.Tests;

public sealed class FilesSkillTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "alxia-files-tests", Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly string _outside;
    private readonly FilesSkillOptions _options = new();
    private readonly FilesSkill _skill;

    public FilesSkillTests()
    {
        _root = Path.Combine(_base, "root");
        _outside = Path.Combine(_base, "outside");
        Directory.CreateDirectory(Path.Combine(_root, "docs", "sub"));
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_root, "bin", "salida.txt"), "bomba compilada\n");

        File.WriteAllText(Path.Combine(_root, "README.md"), "Proyecto de prueba\nsegunda línea\n");
        File.WriteAllLines(Path.Combine(_root, "docs", "manual.md"), Enumerable.Range(1, 10).Select(i => $"línea {i}"));
        File.WriteAllText(Path.Combine(_root, "docs", "sub", "notas.txt"), "nada\nLa BOMBA-12 vibra\n");
        File.WriteAllText(Path.Combine(_root, "docs", "sub", "otras.md"), "bomba de reserva\n");
        File.WriteAllText(Path.Combine(_root, ".env"), "PASSWORD=bomba\n");
        File.WriteAllText(Path.Combine(_root, ".git", "config"), "bomba\n");
        File.WriteAllBytes(Path.Combine(_root, "imagen.bin"), [1, 2, 0, 3, 0, 4]);
        File.WriteAllText(Path.Combine(_outside, "secreto.txt"), "bomba fuera de la raíz\n");

        _options.Targets["docs"] = new FileTarget { Root = _root, Description = "Documentación de prueba" };
        _skill = new FilesSkill(_options);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        // Links are removed first so deleting the tree never reaches what they point to.
        foreach (var link in new[] { Path.Combine(_root, "enlace"), Path.Combine(_root, "enlace.txt") })
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }
            else if (File.Exists(link))
            {
                File.Delete(link);
            }
        }

        Directory.Delete(_base, recursive: true);
    }

    [Fact]
    public void Targets_are_listed_by_alias_without_their_real_path()
    {
        var targets = _skill.ListTargets();

        var target = Assert.Single(targets.Targets);
        Assert.Equal("docs", target.Target);
        Assert.DoesNotContain(_root, JsonSerializer.Serialize(targets), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Listing_shows_folders_first_and_hides_denied_names()
    {
        var listing = _skill.List("docs");

        Assert.Equal(["bin", "docs", "imagen.bin", "README.md"], listing.Entries.Select(e => e.Name));
        Assert.Equal("dir", listing.Entries[0].Type);
        Assert.False(listing.Truncated);
        Assert.Equal("", listing.Path);
    }

    [Fact]
    public void Listing_is_cut_at_the_entry_limit()
    {
        _options.MaxEntries = 2;

        var listing = _skill.List("docs");

        Assert.Equal(2, listing.Entries.Count);
        Assert.True(listing.Truncated);
    }

    [Fact]
    public async Task Reading_returns_a_window_of_lines_and_where_to_continue()
    {
        var first = await _skill.ReadAsync("docs", "docs/manual.md", startLine: 1, maxLines: 4, Ct);

        Assert.Equal("línea 1\nlínea 2\nlínea 3\nlínea 4\n", first.Text);
        Assert.True(first.Truncated);
        Assert.Equal(5, first.NextLine);

        var rest = await _skill.ReadAsync("docs", "docs\\manual.md", startLine: 5, maxLines: 100, Ct);

        Assert.Equal(6, rest.LineCount);
        Assert.False(rest.Truncated);
        Assert.Null(rest.NextLine);
        Assert.Equal("docs/manual.md", rest.Path);
    }

    [Fact]
    public async Task Reading_is_cut_at_the_byte_limit()
    {
        _options.MaxReadBytes = 20;

        var content = await _skill.ReadAsync("docs", "docs/manual.md", cancellationToken: Ct);

        Assert.Equal(2, content.LineCount);
        Assert.True(content.Truncated);
        Assert.Equal(3, content.NextLine);
    }

    [Theory]
    [InlineData("../outside/secreto.txt", "invalid_path")]
    [InlineData("docs/../../outside/secreto.txt", "invalid_path")]
    [InlineData("/etc/passwd", "invalid_path")]
    [InlineData("C:\\Windows\\win.ini", "invalid_path")]
    [InlineData("~/secreto.txt", "invalid_path")]
    [InlineData("README.md:stream", "invalid_path")]
    [InlineData(".env", "access_denied")]
    [InlineData(".git/config", "access_denied")]
    [InlineData("no-existe.txt", "not_found")]
    [InlineData("docs", "not_a_file")]
    [InlineData("imagen.bin", "binary_file")]
    public async Task Reading_refuses_what_it_must_not_read(string path, string expectedCode)
    {
        var exception = await Assert.ThrowsAsync<ToolException>(() => _skill.ReadAsync("docs", path, cancellationToken: Ct));

        Assert.Equal(expectedCode, exception.Code);
        Assert.DoesNotContain(_base, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_unknown_target_is_an_error_that_names_the_valid_ones()
    {
        var exception = await Assert.ThrowsAsync<ToolException>(() => _skill.ReadAsync("prod", "README.md", cancellationToken: Ct));

        Assert.Equal("unknown_target", exception.Code);
        Assert.Contains("docs", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_finds_text_in_subfolders_and_skips_denied_and_binary_files()
    {
        var result = await _skill.SearchAsync("docs", "bomba", cancellationToken: Ct);

        Assert.Equal(
            [("bin/salida.txt", 1), ("docs/sub/notas.txt", 2), ("docs/sub/otras.md", 1)],
            result.Matches.Select(m => (m.Path, m.Line ?? 0)));
        Assert.Equal("La BOMBA-12 vibra", result.Matches[1].Text);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task Search_respects_the_file_pattern_and_the_match_limit()
    {
        var byPattern = await _skill.SearchAsync("docs", "bomba", filePattern: "*.md", cancellationToken: Ct);
        Assert.Equal("docs/sub/otras.md", Assert.Single(byPattern.Matches).Path);

        _options.MaxMatches = 1;
        var limited = await _skill.SearchAsync("docs", "bomba", cancellationToken: Ct);
        Assert.Single(limited.Matches);
        Assert.True(limited.Truncated);
    }

    [Fact]
    public async Task The_tree_lists_every_file_once_and_counts_by_extension()
    {
        var tree = _skill.Tree("docs");

        Assert.Equal(
            ["imagen.bin", "README.md", "bin/salida.txt", "docs/manual.md", "docs/sub/notas.txt", "docs/sub/otras.md"],
            tree.Files);
        Assert.Equal(6, tree.FileCount);
        Assert.Equal(
            [(".md", 3), (".txt", 2), (".bin", 1)],
            tree.Extensions.Select(e => (e.Extension, e.Files)));
        Assert.False(tree.Truncated);
        Assert.True(tree.ScanComplete);

        // Build output is left out of trees and searches, but can still be read by its exact path.
        Assert.Equal("bomba compilada\n", (await _skill.ReadAsync("docs", "bin/salida.txt", cancellationToken: Ct)).Text);

        Assert.Equal(["docs/sub/notas.txt", "docs/sub/otras.md"], _skill.Tree("docs", "docs/sub").Files);
    }

    [Fact]
    public async Task Nothing_is_ignored_unless_configured_and_a_call_can_still_include_it()
    {
        Assert.Null(Assert.Single(_skill.ListTargets().Targets).IgnoredNames);

        _options.IgnoredNames.Add("bin");
        var skill = new FilesSkill(_options);

        Assert.Equal(["bin"], Assert.Single(skill.ListTargets().Targets).IgnoredNames);
        Assert.DoesNotContain("bin/salida.txt", skill.Tree("docs").Files);
        Assert.DoesNotContain(skill.List("docs").Entries, e => e.Name == "bin");
        Assert.Empty((await skill.SearchAsync("docs", "compilada", cancellationToken: Ct)).Matches);

        // An ignored name can still be read by its exact path, or included by a call.
        Assert.Equal("bomba compilada\n", (await skill.ReadAsync("docs", "bin/salida.txt", cancellationToken: Ct)).Text);
        Assert.Contains("bin/salida.txt", skill.Tree("docs", includeIgnored: true).Files);
        Assert.Contains(skill.List("docs", includeIgnored: true).Entries, e => e.Name == "bin");
        var withBin = await skill.SearchAsync("docs", "compilada", includeIgnored: true, cancellationToken: Ct);
        Assert.Equal("bin/salida.txt", Assert.Single(withBin.Matches).Path);

        // Denied names stay out whatever the call asks for.
        Assert.DoesNotContain(skill.Tree("docs", includeIgnored: true).Files, f => f.StartsWith(".git", StringComparison.Ordinal) || f == ".env");

        // A target can replace the list, and an empty one ignores nothing.
        _options.Targets["todo"] = new FileTarget { Root = _root, IgnoredNames = [] };
        Assert.Contains("bin/salida.txt", new FilesSkill(_options).Tree("todo").Files);
    }

    [Fact]
    public void A_tree_over_the_limit_keeps_exact_counts()
    {
        _options.MaxTreeFiles = 2;

        var tree = _skill.Tree("docs");

        Assert.Equal(2, tree.Files.Count);
        Assert.Equal(6, tree.FileCount);
        Assert.Equal(6, tree.Extensions.Sum(e => e.Files));
        Assert.True(tree.Truncated);
        Assert.True(tree.ScanComplete);
    }

    [Fact]
    public async Task Links_are_not_followed_out_of_the_root()
    {
        var link = Path.Combine(_root, "enlace");
        if (!TryCreateDirectoryLink(link, _outside))
        {
            Assert.Skip("This machine cannot create directory links.");
        }

        Assert.True(File.Exists(Path.Combine(link, "secreto.txt")), "The link must work for the test to mean anything.");

        var read = await Assert.ThrowsAsync<ToolException>(
            () => _skill.ReadAsync("docs", "enlace/secreto.txt", cancellationToken: Ct));
        Assert.Equal("access_denied", read.Code);

        Assert.Equal("access_denied", Assert.Throws<ToolException>(() => _skill.List("docs", "enlace")).Code);
        Assert.DoesNotContain(_skill.List("docs").Entries, entry => entry.Name == "enlace");

        var search = await _skill.SearchAsync("docs", "fuera de la raíz", cancellationToken: Ct);
        Assert.Empty(search.Matches);
    }

    [Fact]
    public async Task Through_the_catalog_the_model_gets_json_and_the_audit_gets_a_summary()
    {
        var audit = new RecordingSink();
        var catalog = new ToolCatalogBuilder { AuditSink = audit }.AddSkill(_skill).Build();
        var functions = catalog
            .CreateFunctions(() => new InvocationContext("alexander", "test", "none", "c1"))
            .ToDictionary(f => f.Name);

        Assert.Equal(["file_list", "file_list_targets", "file_read", "file_read_pdf", "file_read_sheet", "file_read_word", "file_search", "file_tree", "file_view_image", "file_view_pdf_page"], functions.Keys.Order());
        Assert.All(catalog.Tools, tool => Assert.Equal(ToolEffect.Read, tool.Effect));

        var result = (JsonElement)(await functions["file_read"].InvokeAsync(
            new AIFunctionArguments { ["target"] = "docs", ["path"] = "docs/manual.md", ["maxLines"] = 2 }, Ct))!;

        Assert.Equal("línea 1\nlínea 2\n", result.GetProperty("text").GetString());
        Assert.Equal(3, result.GetProperty("nextLine").GetInt32());

        var denied = (JsonElement)(await functions["file_read"].InvokeAsync(
            new AIFunctionArguments { ["target"] = "docs", ["path"] = "../outside/secreto.txt" }, Ct))!;
        Assert.Equal("invalid_path", denied.GetProperty("error").GetProperty("code").GetString());

        Assert.Equal(2, audit.Records.Count);
        Assert.Equal("docs", audit.Records[0].Target);
        Assert.True(audit.Records[0].Result!.Truncated);
        Assert.Equal(2, audit.Records[0].Result!.ItemCount);
        Assert.Equal(AuditOutcome.Error, audit.Records[1].Outcome);
        Assert.Equal("../outside/secreto.txt", audit.Records[1].Arguments.GetProperty("path").GetString());
    }

    private static bool TryCreateDirectoryLink(string link, string destination)
    {
        try
        {
            Directory.CreateSymbolicLink(link, destination);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows without developer mode cannot create symbolic links, but it can create junctions.
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, destination])
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        process!.WaitForExit();
        return process.ExitCode == 0 && Directory.Exists(link);
    }

    private sealed class RecordingSink : IAuditSink
    {
        public List<AuditRecord> Records { get; } = [];

        public ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return ValueTask.CompletedTask;
        }
    }
}
