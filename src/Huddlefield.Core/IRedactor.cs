namespace Huddlefield.Core;

/// <summary>Redacts and pseudonymizes a validated session; implemented in Huddlefield.Privacy.</summary>
public interface IRedactor
{
    Redaction Redact(Session session);
}
