namespace Huddlefield.Store;

/// <summary>
/// Two people can't be merged because both appear in the same stored session; their numbers there can't be combined
/// without guessing.
/// </summary>
public sealed class MergeConflictException : Exception
{
    public MergeConflictException()
    {
    }

    public MergeConflictException(string message)
        : base(message)
    {
    }

    public MergeConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
