namespace Huddlefield.Cli;

/// <summary>What the coach typed after <c>huddlefield ask</c>.</summary>
/// <param name="Question">Null only with <paramref name="CheckOnly"/>.</param>
/// <param name="Codes">Leave pseudonyms in the answer instead of names.</param>
/// <param name="Yes">Send one question without asking first.</param>
/// <param name="CheckOnly">Only check the store and the tools; nothing is sent.</param>
public sealed record AskRequest(string? Question, string Team, string DatabasePath, string Model, bool Codes, bool Yes, bool CheckOnly);
