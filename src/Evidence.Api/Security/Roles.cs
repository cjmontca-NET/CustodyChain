namespace Evidence.Api.Security;

/// <summary>Realm roles defined in <c>keycloak/realm-export.json</c>; they arrive in the token's <c>roles</c> claim.</summary>
public static class Roles
{
    public const string Investigator = "Investigator";
    public const string Custodian = "Custodian";
    public const string Auditor = "Auditor";

    public static readonly string[] All = [Investigator, Custodian, Auditor];
}

/// <summary>Authorization policies, named after what they allow rather than after who gets it.</summary>
public static class Policies
{
    /// <summary>Create case files and upload evidence.</summary>
    public const string Register = "Register";

    /// <summary>Read the bytes of an evidence item (download / preview); creates a custody event.</summary>
    public const string ReadContent = "ReadContent";

    /// <summary>Change custody: transfer an item, seal a case file.</summary>
    public const string ChangeCustody = "ChangeCustody";

    /// <summary>Ask the AI to analyse an item (this reads its content, so it is logged).</summary>
    public const string Analyze = "Analyze";

    /// <summary>Approve an AI proposal. A person decides; the AI never applies anything itself (business rule 6).</summary>
    public const string Approve = "Approve";

    /// <summary>Read metadata and custody logs. Auditors may do this; they may not touch the content.</summary>
    public const string ReadMetadata = "ReadMetadata";

    /// <summary>Run a verification when anonymous verification is switched off.</summary>
    public const string Verify = "Verify";
}
