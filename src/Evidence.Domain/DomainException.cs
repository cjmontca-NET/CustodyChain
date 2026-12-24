namespace Evidence.Domain;

/// <summary>Base type for business-rule violations raised by the domain model.</summary>
public abstract class DomainException(string message) : Exception(message);

/// <summary>Business rule 2: the same SHA-256 cannot be registered twice in one case file.</summary>
public sealed class DuplicateEvidenceException(string caseFileReference, Sha256Hash hash)
    : DomainException($"Evidence with SHA-256 {hash} is already registered in case file {caseFileReference}.")
{
    public Sha256Hash Hash { get; } = hash;
}

/// <summary>Business rule 3: a sealed case file accepts no new evidence.</summary>
public sealed class CaseFileSealedException(string caseFileReference)
    : DomainException($"Case file {caseFileReference} is sealed and does not accept changes.");

/// <summary>A custody transfer must name a new, different custodian.</summary>
public sealed class InvalidCustodyTransferException(string message) : DomainException(message);
