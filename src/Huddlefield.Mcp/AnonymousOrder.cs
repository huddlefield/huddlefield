using System.Security.Cryptography;

namespace Huddlefield.Mcp;

/// <summary>
/// The last tie-break when ordering people who get an anon-n label (no <c>role_profile</c>). Anything stable across
/// meetings, such as the pseudonym or the person id, would put the same two tied people in the same order in every
/// meeting and so link their labels (M6 close). A hash of the meeting and the person holds for one meeting, so every
/// call on it gives the same labels, and differs between meetings.
/// </summary>
internal static class AnonymousOrder
{
    public static string Key(Guid sessionId, Guid personId) =>
        Convert.ToHexString(SHA256.HashData([.. sessionId.ToByteArray(), .. personId.ToByteArray()]));
}
