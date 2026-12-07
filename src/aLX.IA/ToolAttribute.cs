namespace aLX.IA;

/// <summary>
/// Marks a public method of a skill class as a tool the model can call. The description the model
/// reads comes from <see cref="System.ComponentModel.DescriptionAttribute"/> on the method and on
/// its parameters.
/// </summary>
/// <param name="name">Stable snake_case name prefixed with the skill, such as <c>db_query</c>.</param>
/// <param name="effect">What the tool does to its target. Always explicit, never defaulted.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ToolAttribute(string name, ToolEffect effect) : Attribute
{
    public string Name { get; } = name;

    public ToolEffect Effect { get; } = effect;
}
