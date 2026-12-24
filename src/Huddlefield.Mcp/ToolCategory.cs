namespace Huddlefield.Mcp;

/// <summary>The error categories a tool result may carry (ADR 0013).</summary>
internal static class ToolCategory
{
    /// <summary>An argument is malformed or unknown; fix it and call again.</summary>
    public const string InvalidInput = "invalid_input";

    /// <summary>No such session or person, or one whose consent doesn't cover the call (the two look the same).</summary>
    public const string NotFound = "not_found";

    /// <summary>The data exists but consent doesn't cover returning it.</summary>
    public const string Consent = "consent";

    /// <summary>The store is missing, busy, or at another schema version.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>A bug in the server.</summary>
    public const string Internal = "internal";
}
