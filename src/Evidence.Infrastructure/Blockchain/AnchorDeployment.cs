namespace Evidence.Infrastructure.Blockchain;

/// <summary>Record of a contract deployed by this system, so the API and the worker agree on the address.</summary>
public sealed class AnchorDeployment
{
    public long ChainId { get; set; }
    public string Address { get; set; } = string.Empty;
    public string TxHash { get; set; } = string.Empty;
    public DateTimeOffset DeployedAt { get; set; }
}
