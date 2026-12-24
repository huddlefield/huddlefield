using Huddlefield.Core;
using Microsoft.Extensions.AI;

namespace Huddlefield.Llm;

/// <summary>
/// The lens, synthesis and remedy-selection runners of one run, sharing one client that is created only when a model call is made, so a
/// run without lenses needs no API key.
/// </summary>
public sealed class ModelRunners
{
    private IChatClient? _client;

    public ILensRunner Lens() => new LensRunner(Client());

    public ISynthesisRunner Synthesis() => new SynthesisRunner(Client());

    public ISelectionRunner Selection() => new SelectionRunner(Client());

    private IChatClient Client() => _client ??= ChatClientFactory.Create();
}
