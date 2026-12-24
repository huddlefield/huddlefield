namespace Huddlefield.Store;

/// <summary>
/// A read-only open found no usable store (ADR 0013). The message names no path, so callers can show it to anyone.
/// </summary>
public sealed class StoreUnavailableException : Exception
{
    public StoreUnavailableException()
        : this(StoreUnavailableReason.Unspecified)
    {
    }

    public StoreUnavailableException(string message)
        : base(message)
    {
    }

    public StoreUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public StoreUnavailableException(StoreUnavailableReason reason)
        : base(Describe(reason)) => Reason = reason;

    /// <summary>Why the store can't be used.</summary>
    public StoreUnavailableReason Reason { get; }

    private static string Describe(StoreUnavailableReason reason) => reason switch
    {
        StoreUnavailableReason.Missing => "There is no store at the given path.",
        StoreUnavailableReason.OlderSchema => "The store was made by an older Huddlefield; run any huddlefield command on it once to upgrade it.",
        StoreUnavailableReason.NewerSchema => "The store was made by a newer Huddlefield; update Huddlefield to use it.",
        _ => "The store can't be used.",
    };
}
