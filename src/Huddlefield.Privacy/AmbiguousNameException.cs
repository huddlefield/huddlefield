namespace Huddlefield.Privacy;

/// <summary>
/// A name in a coach's question fits more than one person. The message lists the choices by name, so it is for the
/// coach's own screen only: never log it or send it anywhere.
/// </summary>
public sealed class AmbiguousNameException : Exception
{
    public AmbiguousNameException()
    {
    }

    public AmbiguousNameException(string message)
        : base(message)
    {
    }

    public AmbiguousNameException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
