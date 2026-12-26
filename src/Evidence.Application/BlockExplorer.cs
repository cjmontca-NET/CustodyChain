using System.Buffers;

namespace Evidence.Application;

/// <summary>
/// Maps a chain id to the public block explorer that shows its contracts and transactions, so a verifier can open the
/// anchor on their own instead of trusting this API. Local chains (Anvil, 31337) have no explorer: the result is null.
/// </summary>
public static class BlockExplorer
{
    public const long ArbitrumOne = 42161;
    public const long ArbitrumSepolia = 421614;

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    private static readonly Dictionary<long, string> BaseUrls = new()
    {
        [ArbitrumOne] = "https://arbiscan.io",
        [ArbitrumSepolia] = "https://sepolia.arbiscan.io",
    };

    /// <summary>Page of the contract, or null when the chain has no known explorer.</summary>
    public static string? ContractUrl(long chainId, string address) =>
        BaseUrls.TryGetValue(chainId, out var baseUrl) && IsHex(address, 40) ? $"{baseUrl}/address/{address}" : null;

    /// <summary>Page of the transaction, or null when the chain has no known explorer.</summary>
    public static string? TransactionUrl(long chainId, string txHash) =>
        BaseUrls.TryGetValue(chainId, out var baseUrl) && IsHex(txHash, 64) ? $"{baseUrl}/tx/{txHash}" : null;

    // Only well-formed 0x hex is ever put in a URL: the value comes from our own database, but a link is cheap to get wrong.
    private static bool IsHex(string value, int digits) =>
        value.Length == digits + 2
        && value.StartsWith("0x", StringComparison.Ordinal)
        && value.AsSpan(2).IndexOfAnyExcept(HexDigits) < 0;
}
