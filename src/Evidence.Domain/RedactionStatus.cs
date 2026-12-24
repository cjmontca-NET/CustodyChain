namespace Evidence.Domain;

public enum RedactionStatus
{
    /// <summary>No redaction has been proposed.</summary>
    None = 0,
    /// <summary>An AI redaction proposal is waiting for human approval.</summary>
    Proposed = 1,
    /// <summary>A human-approved redacted derivative exists.</summary>
    Redacted = 2,
}
