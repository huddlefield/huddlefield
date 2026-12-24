namespace Huddlefield.Llm;

/// <summary>
/// One model a lens can run on, from <c>lenses/models.json</c>.
/// </summary>
/// <param name="Name">What lens.json <c>model_tier</c> and <c>analyze --model</c> use, e.g. sonnet.</param>
/// <param name="Provider">Who runs it; only <c>anthropic</c> for now (the consent form names Claude).</param>
/// <param name="Id">The provider's model id, e.g. claude-sonnet-5-5.</param>
public sealed record ModelEntry(string Name, string Provider, string Id);
