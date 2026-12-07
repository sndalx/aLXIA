using System.Text;
using System.Text.RegularExpressions;

namespace aLX.IA.Ssh;

/// <summary>Builds the command line of a catalog command from the values the model gives.</summary>
internal static partial class SshCommandLine
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    [GeneratedRegex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}")]
    private static partial Regex Placeholder();

    /// <summary>Names of the placeholders in a command line.</summary>
    public static IReadOnlySet<string> Placeholders(string commandLine) =>
        Placeholder().Matches(commandLine).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Checks every value against its pattern and puts it in the command line quoted for a POSIX
    /// shell, so a value is always one literal argument.
    /// </summary>
    public static string Render(string name, SshCommandDefinition command, IReadOnlyDictionary<string, string> arguments)
    {
        foreach (var argument in arguments.Keys)
        {
            if (!command.Parameters.ContainsKey(argument))
            {
                throw new ToolException(
                    "invalid_argument",
                    $"Command '{name}' has no parameter '{argument}'. Parameters: {Describe(command)}.");
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (parameter, definition) in command.Parameters)
        {
            if (!arguments.TryGetValue(parameter, out var value))
            {
                throw new ToolException("invalid_argument", $"Command '{name}' needs parameter '{parameter}'.");
            }

            if (value.Any(char.IsControl) || !Matches(definition.Pattern, value))
            {
                throw new ToolException(
                    "invalid_argument",
                    $"The value of '{parameter}' does not match its pattern {definition.Pattern}.");
            }

            values[parameter] = Quote(value);
        }

        return Placeholder().Replace(command.CommandLine, match => values[match.Groups[1].Value]);
    }

    public static bool Matches(string pattern, string value)
    {
        try
        {
            return Regex.IsMatch(value, $"^(?:{pattern})$", RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>Single quotes, with any single quote inside closed, escaped and reopened.</summary>
    public static string Quote(string value)
    {
        var quoted = new StringBuilder(value.Length + 2).Append('\'');
        foreach (var c in value)
        {
            quoted.Append(c == '\'' ? "'\\''" : c.ToString());
        }

        return quoted.Append('\'').ToString();
    }

    private static string Describe(SshCommandDefinition command) =>
        command.Parameters.Count == 0 ? "none" : string.Join(", ", command.Parameters.Keys);
}
