namespace Evidence.Infrastructure.Blockchain;

/// <summary>Section <c>Blockchain</c> of the configuration.</summary>
public sealed class BlockchainOptions
{
    public const string SectionName = "Blockchain";

    /// <summary>JSON-RPC endpoint of the EVM node (Anvil locally, Arbitrum Sepolia in the public demo).</summary>
    public string RpcUrl { get; set; } = string.Empty;

    /// <summary>
    /// Address of an already deployed <c>EvidenceAnchor</c>. When empty the address is read from the
    /// <c>anchor_deployments</c> table (written by <see cref="DeployIfMissing"/>).
    /// </summary>
    public string? ContractAddress { get; set; }

    /// <summary>
    /// Signing key of the anchorer. Worker only. NEVER commit a real key: use user secrets or the environment.
    /// (Anvil's well-known development key is fine locally.)
    /// </summary>
    public string? PrivateKey { get; set; }

    /// <summary>Deploy the contract at startup when there is none (development only).</summary>
    public bool DeployIfMissing { get; set; }

    /// <summary>First delay of the exponential backoff applied to read calls against the node.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(RpcUrl);
}
