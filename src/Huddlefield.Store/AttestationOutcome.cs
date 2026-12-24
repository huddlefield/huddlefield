using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// What <see cref="ConsentStore.AttestAsync"/> did for one person.
/// </summary>
/// <param name="Person">The person named in the attestation.</param>
/// <param name="SkipReason">Null when recorded; otherwise why their own choice won (<see cref="ConsentAttestation"/>).</param>
/// <param name="ReplacedAttestation">True when the record replaced an earlier coach attestation.</param>
public sealed record AttestationOutcome(Person Person, string? SkipReason, bool ReplacedAttestation);
