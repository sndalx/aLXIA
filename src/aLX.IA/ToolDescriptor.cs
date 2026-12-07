namespace aLX.IA;

/// <summary>What the catalog knows about a tool, without any way to invoke it.</summary>
/// <param name="Name">Stable snake_case name, such as <c>db_query</c>.</param>
/// <param name="Skill">The skill prefix of the name, such as <c>db</c>.</param>
/// <param name="Description">The description offered to the model.</param>
/// <param name="Effect">What the tool does to its target.</param>
public sealed record ToolDescriptor(string Name, string Skill, string Description, ToolEffect Effect);
