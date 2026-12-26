using System.Numerics;
using Nethereum.ABI.FunctionEncoding.Attributes;
using Nethereum.Contracts;

namespace Evidence.Infrastructure.Blockchain;

// Typed messages for contracts/src/EvidenceAnchor.sol (what Nethereum's generator would emit for this ABI).

[Function("anchor")]
internal sealed class AnchorFunction : FunctionMessage
{
    [Parameter("uint256", "batchId", 1)] public BigInteger BatchId { get; set; }
    [Parameter("bytes32", "merkleRoot", 2)] public byte[] MerkleRoot { get; set; } = [];
    [Parameter("uint64", "fromSeq", 3)] public ulong FromSeq { get; set; }
    [Parameter("uint64", "toSeq", 4)] public ulong ToSeq { get; set; }
}

[Function("getRoot", typeof(GetRootOutput))]
internal sealed class GetRootFunction : FunctionMessage
{
    [Parameter("uint256", "batchId", 1)] public BigInteger BatchId { get; set; }
}

[FunctionOutput]
internal sealed class GetRootOutput : IFunctionOutputDTO
{
    [Parameter("bytes32", "root", 1)] public byte[] Root { get; set; } = [];
    [Parameter("uint64", "fromSeq", 2)] public ulong FromSeq { get; set; }
    [Parameter("uint64", "toSeq", 3)] public ulong ToSeq { get; set; }
    [Parameter("uint256", "timestamp", 4)] public BigInteger Timestamp { get; set; }
}

[Event("RootAnchored")]
internal sealed class RootAnchoredEvent : IEventDTO
{
    [Parameter("uint256", "batchId", 1, true)] public BigInteger BatchId { get; set; }
    [Parameter("bytes32", "merkleRoot", 2, true)] public byte[] MerkleRoot { get; set; } = [];
    [Parameter("uint64", "fromSeq", 3, false)] public ulong FromSeq { get; set; }
    [Parameter("uint64", "toSeq", 4, false)] public ulong ToSeq { get; set; }
    [Parameter("uint256", "timestamp", 5, false)] public BigInteger Timestamp { get; set; }
}

internal sealed class EvidenceAnchorDeployment : ContractDeploymentMessage
{
    public EvidenceAnchorDeployment() : base(EvidenceAnchorArtifact.Bytecode()) { }

    [Parameter("address", "admin", 1)] public string Admin { get; set; } = string.Empty;
    [Parameter("address", "anchorer", 2)] public string Anchorer { get; set; } = string.Empty;
}

/// <summary>Where the compiled contract comes from.</summary>
internal static class EvidenceAnchorArtifact
{
    /// <summary>Selector of the custom error <c>BatchNotFound(uint256)</c>.</summary>
    public const string BatchNotFoundSelector = "0x9de3becd";

    public static string Bytecode()
    {
        using var stream = typeof(EvidenceAnchorArtifact).Assembly.GetManifestResourceStream("EvidenceAnchor.bytecode")
            ?? throw new InvalidOperationException("The EvidenceAnchor bytecode resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }
}
