using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// A consent record to add; the store gives it its id and <c>recorded_at</c>. See <see cref="ConsentRecord"/> for the
/// fields.
/// </summary>
public sealed record NewConsent(
    ConsentMethod Method,
    IReadOnlySet<ConsentScope> Scopes,
    DateOnly GivenOn,
    string RecordedBy,
    string? TemplateVersion = null,
    string? FileSha256 = null,
    string? FileName = null,
    string? Statement = null);
