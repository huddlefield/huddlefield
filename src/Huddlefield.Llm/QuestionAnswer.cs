namespace Huddlefield.Llm;

/// <summary>How one question to <see cref="QuestionRunner"/> ended.</summary>
/// <param name="Text">The answer, with pseudonyms; null when there is none.</param>
/// <param name="Problem">Why there is no answer: a fixed text that never quotes a request or an answer; null when there is one.</param>
/// <param name="CostUsd">What the answered calls cost at list prices, also when the question failed.</param>
/// <param name="KeyRejected">The API key was refused, so no later question can work either.</param>
public sealed record QuestionAnswer(string? Text, string? Problem, decimal CostUsd, bool KeyRejected = false);
