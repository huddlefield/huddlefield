namespace Huddlefield.Store;

/// <summary>
/// A workspace with the requested name (ignoring ASCII case) is already in the store.
/// </summary>
public sealed class WorkspaceExistsException : Exception
{
    public WorkspaceExistsException()
    {
    }

    public WorkspaceExistsException(string message)
        : base(message)
    {
    }

    public WorkspaceExistsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
