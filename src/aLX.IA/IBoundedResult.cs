namespace aLX.IA;

/// <summary>
/// Implemented by tool results that apply an explicit limit (rows, bytes), so the model and the
/// audit log can tell when the answer is incomplete.
/// </summary>
public interface IBoundedResult
{
    /// <summary>True when the limit cut the result short.</summary>
    bool Truncated { get; }

    /// <summary>Number of items returned (rows, entries, lines), when that makes sense.</summary>
    int? ItemCount { get; }
}
