using System.Net;
using System.Text;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Stands in for the Claude API under the real SDK client, offline: each request takes the next queued step (an error
/// status, an exception to throw, a text answer, or a JsonElement: the answer's content blocks, ending in a tool call), then a valid "{}" answer. Tests reach the SDK's retries and
/// errors through it without naming SDK types (only Huddlefield.Llm references the SDK).
/// </summary>
internal sealed class StubApiHandler(string replyModel = "claude-sonnet-5-5", params object[] steps) : HttpMessageHandler
{
    /// <summary>Written into every error body; it must never reach a reason or a note.</summary>
    public const string ErrorBodyMarker = "quoted request text";

    private readonly Queue<object> _steps = new(steps);
    private HttpRequestMessage? _request;

    public int Requests { get; private set; }

    public Uri? Address => _request?.RequestUri;

    public string Body { get; private set; } = "";

    public string Header(string name) =>
        _request!.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _request = request;
        Requests++;
        Body = await request.Content!.ReadAsStringAsync(cancellationToken);
        var step = _steps.TryDequeue(out var next) ? next : "{}";
        switch (step)
        {
            case Exception error:
                throw error;
            case HttpStatusCode status:
                var body = $$$"""{"type":"error","error":{"type":"api_error","message":"{{{ErrorBodyMarker}}}"}}""";
                // retry-after-ms: 0 lets the SDK retry at once, so a test doesn't wait through its backoff.
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                response.Headers.Add("retry-after-ms", "0");
                return response;
            default:
                var content = step is System.Text.Json.JsonElement blocks
                    ? blocks.GetRawText()
                    : $$$"""[{"type":"text","text":{{{System.Text.Json.JsonSerializer.Serialize((string)step)}}}}]""";
                var stopReason = step is string ? "end_turn" : "tool_use";
                var reply = $$$"""
                    {"id":"msg_1","type":"message","role":"assistant","model":"{{{replyModel}}}",
                     "content":{{{content}}},"stop_reason":"{{{stopReason}}}","stop_sequence":null,
                     "usage":{"input_tokens":10,"output_tokens":5}}
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }
}
