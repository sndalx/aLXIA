namespace aLX.IA;

/// <summary>What a tool does to the resource it acts on (ADR-0003).</summary>
public enum ToolEffect
{
    /// <summary>Only reads. The only effect that exists in v1.</summary>
    Read,

    /// <summary>Creates or changes data in a reversible or bounded way.</summary>
    Write,

    /// <summary>Deletes data or changes it irreversibly.</summary>
    Destructive,
}
