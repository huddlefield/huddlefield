namespace Huddlefield.Core;

/// <summary>One trigger condition as the selection call reads it.</summary>
/// <param name="Measure">What code measured, e.g. <c>speaking_share_vs_even</c> or <c>action-modes.move share</c>.</param>
/// <param name="Op">At least or at most.</param>
/// <param name="Threshold">The entry's threshold, inclusive.</param>
public sealed record SelectionCondition(string Measure, ConditionOp Op, double Threshold);
