using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>
/// The <c>debrief</c> prompt (M6 Step 4, ADR 0013): a fixed template that tells the coach's Claude how to debrief one
/// stored meeting through the tools and resources. It reads nothing from the store, so every number still comes through
/// a tool that checks consent; the only input put back into the text is the session id, after it parsed as a GUID.
/// </summary>
internal static class DebriefPrompt
{
    public const string Name = "debrief";

    private const string SessionIdArgument = "session_id";

    public const string BadArgumentsMessage =
        "The debrief prompt takes one argument, session_id: a session id as list_sessions returns it.";

    public static Prompt Definition { get; } = new()
    {
        Name = Name,
        Title = "Debrief a meeting",
        Description = "Draft a coach's debrief of one stored meeting from its metrics and findings, with utterance ids as "
            + "evidence. Needs a session id from list_sessions.",
        Arguments =
        [
            new PromptArgument
            {
                Name = SessionIdArgument,
                Description = "The meeting's session id, as list_sessions returns it.",
                Required = true,
            },
        ],
    };

    /// <exception cref="McpProtocolException">Any argument other than one valid session id (fixed message, not echoed).</exception>
    public static GetPromptResult Get(IDictionary<string, JsonElement>? arguments)
    {
        if (arguments is not { Count: 1 }
            || !arguments.TryGetValue(SessionIdArgument, out var value)
            || !Arguments.TryParseSessionId(value, out var id))
        {
            throw new McpProtocolException(BadArgumentsMessage, McpErrorCode.InvalidParams);
        }

        return new GetPromptResult
        {
            Description = "Debrief one stored meeting through the Huddlefield tools.",
            // The same text however git checked out this file's line ends.
            Messages = [new PromptMessage { Role = Role.User, Content = new TextContentBlock { Text = Text(id).ReplaceLineEndings("\n") } }],
        };
    }

    private static string Text(Guid id) => $"""
        Prepare a debrief for me, the coach, of the meeting with session id {id:D}. Use only the Huddlefield tools and resources:

        1. Call get_session_metrics with this session_id: speaking time, turns, questions and interruptions.
        2. Call get_findings with this session_id: each lens's codes and patterns, with utterance ids as evidence.
        3. For each lens in the findings, read lens://<lens id> to see what its codes mean before you interpret them. If a
           lens has no resource, say so and report its codes as they are, without interpreting them.
        4. Only for a change worth noting, call compare_sessions for one person and one metric to see earlier meetings.

        Write the debrief in four parts:
        - How the conversation went: who proposed, followed, challenged, built on or stood back, each point with the
          utterance ids it rests on.
        - The patterns found, and what each means according to its lens resource.
        - What isn't shown: report the counts the tools give for withheld or not shown items as they are, and don't guess
          what they hold.
        - Two or three open questions I could explore with the team.

        Rules:
        - Describe roles and behaviour in this meeting, never personality, feelings, intentions or diagnoses.
        - Name people only as the tools do (P3, anon-1). Don't ask for or guess names. An anon label holds within one
          result only, so don't match anon labels across results.
        - Don't suggest remedies for a person. Suggestions come only from huddlefield analyze, which checks each person's
          consent; read a playbook://<entry id> resource only to explain a suggestion I mention.
        - If a tool says the session is withheld or not found, say so and stop; don't try to work around it.
        """;
}
