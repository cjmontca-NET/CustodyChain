using System.Globalization;
using System.Numerics;
using Evidence.Application;
using Evidence.Domain;
using Evidence.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nethereum.JsonRpc.Client;
using Nethereum.RPC.Eth.DTOs;
using Nethereum.Web3;
using Nethereum.Web3.Accounts;
using Polly;
using Polly.Registry;

namespace Evidence.Infrastructure.Blockchain;

/// <summary>
/// <see cref="IAnchorRegistry"/> over JSON-RPC with Nethereum. Reads (<c>getRoot</c>, receipts, logs) go through a
/// retry pipeline with exponential backoff; <c>anchor</c> is sent exactly once per call because
/// <see cref="AnchoringService"/> decides, by asking the contract, whether a resend is safe.
/// </summary>
internal sealed class NethereumAnchorRegistry : IAnchorRegistry, IDisposable
{
    public const string ResiliencePipelineName = "blockchain-rpc";

    private static readonly string RootAnchoredTopic = "0x" + Convert.ToHexStringLower(
        Keccak256.Hash("RootAnchored(uint256,bytes32,uint64,uint64,uint256)"u8));

    private readonly BlockchainOptions _options;
    private readonly IServiceScopeFactory _scopes;
    private readonly ResiliencePipeline _pipeline;
    private readonly ILogger<NethereumAnchorRegistry> _logger;
    private readonly Lazy<Web3> _web3;
    private readonly SemaphoreSlim _targetLock = new(1, 1);
    private AnchorTarget? _target;
    private long? _chainId;

    public NethereumAnchorRegistry(
        IOptions<BlockchainOptions> options,
        IServiceScopeFactory scopes,
        ResiliencePipelineProvider<string> pipelines,
        ILogger<NethereumAnchorRegistry> logger)
    {
        _options = options.Value;
        _scopes = scopes;
        _pipeline = pipelines.GetPipeline(ResiliencePipelineName);
        _logger = logger;
        _web3 = new Lazy<Web3>(CreateWeb3);
    }

    private Web3 Web3 => _web3.Value;

    private Web3 CreateWeb3()
    {
        if (!_options.IsConfigured)
        {
            throw new AnchorRegistryException("Blockchain:RpcUrl is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.PrivateKey))
        {
            return new Web3(_options.RpcUrl); // read-only (API)
        }

        // Account without a chain id: legacy-safe signing is resolved by Nethereum from eth_chainId when sending.
        return new Web3(new Account(_options.PrivateKey), _options.RpcUrl);
    }

    private async Task<long> GetChainIdAsync(CancellationToken ct)
    {
        if (_chainId is { } cached)
        {
            return cached;
        }

        var id = await CallAsync(_ => Web3.Eth.ChainId.SendRequestAsync(), ct);
        _chainId = (long)id.Value;
        return _chainId.Value;
    }

    public async Task<AnchorTarget> GetTargetAsync(CancellationToken ct)
    {
        if (_target is not null)
        {
            return _target;
        }

        await _targetLock.WaitAsync(ct);
        try
        {
            return _target ??= await ResolveTargetAsync(ct)
                ?? throw new AnchorRegistryException(
                    "No EvidenceAnchor contract is deployed. Set Blockchain:ContractAddress or enable Blockchain:DeployIfMissing in the worker.");
        }
        finally
        {
            _targetLock.Release();
        }
    }

    public async Task EnsureContractAsync(CancellationToken ct)
    {
        await _targetLock.WaitAsync(ct);
        try
        {
            if (_target is not null || await ResolveTargetAsync(ct) is not null)
            {
                return;
            }

            if (!_options.DeployIfMissing)
            {
                throw new AnchorRegistryException("No EvidenceAnchor contract is deployed and Blockchain:DeployIfMissing is off.");
            }

            _target = await DeployAsync(ct);
        }
        finally
        {
            _targetLock.Release();
        }
    }

    /// <summary>Configured address, else the latest deployment of this chain; null if none (or it has no code).</summary>
    private async Task<AnchorTarget?> ResolveTargetAsync(CancellationToken ct)
    {
        var chainId = await GetChainIdAsync(ct);
        var address = _options.ContractAddress;
        if (string.IsNullOrWhiteSpace(address))
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<EvidenceDbContext>();
            address = await db.AnchorDeployments.AsNoTracking()
                .Where(d => d.ChainId == chainId)
                .OrderByDescending(d => d.DeployedAt)
                .Select(d => d.Address)
                .FirstOrDefaultAsync(ct);
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var code = await CallAsync(_ => Web3.Eth.GetCode.SendRequestAsync(address), ct);
        if (string.IsNullOrEmpty(code) || code == "0x")
        {
            // E.g. a local Anvil that was reset while the database kept its deployment record.
            _logger.LogWarning("There is no contract code at {Address} on chain {ChainId}", address, chainId);
            return null;
        }

        return new AnchorTarget(chainId, address.ToLowerInvariant());
    }

    private async Task<AnchorTarget> DeployAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.PrivateKey))
        {
            throw new AnchorRegistryException("Deploying the contract needs Blockchain:PrivateKey.");
        }

        var chainId = await GetChainIdAsync(ct);
        var deployer = new Account(_options.PrivateKey).Address;
        var message = new EvidenceAnchorDeployment { Admin = deployer, Anchorer = deployer };

        var receipt = await Web3.Eth.GetContractDeploymentHandler<EvidenceAnchorDeployment>()
            .SendRequestAndWaitForReceiptAsync(message, ct);
        if (receipt.Status?.Value != BigInteger.One)
        {
            throw new AnchorRegistryException($"Deployment transaction {receipt.TransactionHash} failed.");
        }

        var address = receipt.ContractAddress.ToLowerInvariant();
        await using (var scope = _scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EvidenceDbContext>();
            db.AnchorDeployments.Add(new AnchorDeployment
            {
                ChainId = chainId,
                Address = address,
                TxHash = receipt.TransactionHash,
                DeployedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }

        _logger.LogInformation("EvidenceAnchor deployed at {Address} on chain {ChainId} ({TxHash})", address, chainId, receipt.TransactionHash);
        return new AnchorTarget(chainId, address);
    }

    public async Task<OnChainBatch?> GetBatchAsync(AnchorBatch batch, CancellationToken ct)
    {
        await EnsureSameChainAsync(batch, ct);
        var query = Web3.Eth.GetContractQueryHandler<GetRootFunction>();
        try
        {
            var output = await CallAsync(
                token => query.QueryDeserializingToObjectAsync<GetRootOutput>(
                    new GetRootFunction { BatchId = batch.Id }, batch.ContractAddress, null), ct);
            return new OnChainBatch(
                Bytes32.FromBytes(output.Root), (long)output.FromSeq, (long)output.ToSeq,
                DateTimeOffset.FromUnixTimeSeconds((long)output.Timestamp));
        }
        catch (Exception ex) when (IsBatchNotFound(ex))
        {
            return null;
        }
    }

    public async Task<string> SubmitAsync(AnchorBatch batch, CancellationToken ct)
    {
        await EnsureSameChainAsync(batch, ct);
        if (string.IsNullOrWhiteSpace(_options.PrivateKey))
        {
            throw new AnchorRegistryException("Anchoring needs Blockchain:PrivateKey (the ANCHORER_ROLE account).");
        }

        var message = new AnchorFunction
        {
            BatchId = batch.Id,
            MerkleRoot = batch.MerkleRoot.Span.ToArray(),
            FromSeq = (ulong)batch.FromSequence,
            ToSeq = (ulong)batch.ToSequence,
        };

        // Deliberately outside the retry pipeline (see class remarks).
        return await Web3.Eth.GetContractTransactionHandler<AnchorFunction>()
            .SendRequestAsync(batch.ContractAddress, message);
    }

    public async Task<TransactionStatus> GetTransactionAsync(string txHash, CancellationToken ct)
    {
        var receipt = await CallAsync(_ => Web3.Eth.Transactions.GetTransactionReceipt.SendRequestAsync(txHash), ct);
        if (receipt is null)
        {
            var tx = await CallAsync(_ => Web3.Eth.Transactions.GetTransactionByHash.SendRequestAsync(txHash), ct);
            return new TransactionStatus(tx is null ? TransactionState.Unknown : TransactionState.Pending, null, 0, null);
        }

        var block = (long)receipt.BlockNumber.Value;
        var gas = (long)receipt.GasUsed.Value;
        if (receipt.Status?.Value != BigInteger.One)
        {
            return new TransactionStatus(TransactionState.Reverted, block, 0, gas);
        }

        var latest = (long)(await CallAsync(_ => Web3.Eth.Blocks.GetBlockNumber.SendRequestAsync(), ct)).Value;
        return new TransactionStatus(TransactionState.Included, block, Math.Max(0, latest - block + 1), gas);
    }

    public async Task<AnchorLocation?> FindAnchorAsync(AnchorBatch batch, CancellationToken ct)
    {
        await EnsureSameChainAsync(batch, ct);
        var filter = new NewFilterInput
        {
            Address = [batch.ContractAddress],
            FromBlock = BlockParameter.CreateEarliest(),
            ToBlock = BlockParameter.CreateLatest(),
            Topics = [RootAnchoredTopic, "0x" + batch.Id.ToString("x64", CultureInfo.InvariantCulture)],
        };

        var logs = await CallAsync(_ => Web3.Eth.Filters.GetLogs.SendRequestAsync(filter), ct);
        var log = logs?.FirstOrDefault();
        return log is null ? null : new AnchorLocation(log.TransactionHash, (long)log.BlockNumber.Value);
    }

    private async Task EnsureSameChainAsync(AnchorBatch batch, CancellationToken ct)
    {
        var chainId = await GetChainIdAsync(ct);
        if (batch.ChainId != chainId)
        {
            throw new AnchorRegistryException(
                $"Batch {batch.Id} was anchored on chain {batch.ChainId} but the configured node is chain {chainId}.");
        }
    }

    /// <summary>
    /// <c>getRoot</c> has a single failure mode, the custom error <c>BatchNotFound</c>, so any contract revert of that
    /// call means "no root for this batch". (Nethereum surfaces it as a generic revert exception whose message
    /// does not carry the error name, hence the type check; the selector check covers raw RPC errors.)
    /// </summary>
    private static bool IsBatchNotFound(Exception ex) =>
        ex.GetType().Name is "SmartContractRevertException" or "SmartContractCustomErrorRevertException"
        || (ex is RpcResponseException rpc
            && rpc.RpcError?.Data?.ToString()?.Contains(
                EvidenceAnchorArtifact.BatchNotFoundSelector[2..], StringComparison.OrdinalIgnoreCase) == true);

    private async Task<T> CallAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        try
        {
            return await _pipeline.ExecuteAsync(async token => await action(token), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or RpcClientUnknownException or RpcClientTimeoutException)
        {
            throw new AnchorRegistryException($"The blockchain node at {_options.RpcUrl} is unreachable: {ex.Message}", ex);
        }
    }

    public void Dispose() => _targetLock.Dispose();
}
