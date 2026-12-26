using Evidence.Application;

namespace Evidence.Domain.Tests;

public class BlockExplorerTests
{
    private const string Address = "0x5FbDB2315678afecb367f032d93F642f64180aa3";
    private static readonly string Tx = "0x" + new string('a', 64);

    [Fact]
    public void Arbitrum_Sepolia_links_to_its_explorer()
    {
        Assert.Equal($"https://sepolia.arbiscan.io/address/{Address}", BlockExplorer.ContractUrl(BlockExplorer.ArbitrumSepolia, Address));
        Assert.Equal($"https://sepolia.arbiscan.io/tx/{Tx}", BlockExplorer.TransactionUrl(BlockExplorer.ArbitrumSepolia, Tx));
    }

    [Fact]
    public void Arbitrum_One_links_to_its_explorer()
    {
        Assert.StartsWith("https://arbiscan.io/address/", BlockExplorer.ContractUrl(BlockExplorer.ArbitrumOne, Address));
    }

    [Theory]
    [InlineData(31337)] // Anvil
    [InlineData(1)]     // unknown to us: no guessing
    public void Chains_without_a_known_explorer_have_no_link(long chainId)
    {
        Assert.Null(BlockExplorer.ContractUrl(chainId, Address));
        Assert.Null(BlockExplorer.TransactionUrl(chainId, Tx));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0x1234")]
    [InlineData("0xZZbDB2315678afecb367f032d93F642f64180aa3")]
    [InlineData("0x5FbDB2315678afecb367f032d93F642f64180aa3/../x")]
    public void Malformed_values_never_become_a_link(string address)
    {
        Assert.Null(BlockExplorer.ContractUrl(BlockExplorer.ArbitrumSepolia, address));
        Assert.Null(BlockExplorer.TransactionUrl(BlockExplorer.ArbitrumSepolia, address));
    }
}
