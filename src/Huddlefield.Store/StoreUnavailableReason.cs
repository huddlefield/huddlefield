namespace Huddlefield.Store;

/// <summary>Why <see cref="StoreDatabase.OpenReadOnlyAsync"/> can't use a store.</summary>
public enum StoreUnavailableReason
{
    /// <summary>Not given (the message-only constructors); shown as a generic failure, never as one of the others.</summary>
    Unspecified,

    /// <summary>There is no file at the path.</summary>
    Missing,

    /// <summary>The store lacks migrations this Huddlefield has; a read-only open can't apply them.</summary>
    OlderSchema,

    /// <summary>The store was created by a newer Huddlefield.</summary>
    NewerSchema,
}
