using Evidence.Domain;

namespace Evidence.Application;

/// <summary>An opened evidence blob. The caller owns (and must dispose) <see cref="Stream"/>.</summary>
public sealed record EvidenceContent(EvidenceItem Item, Stream Stream);

public sealed class EvidenceUseCases(
    ICaseFileRepository repository,
    ICustodyLog custodyLog,
    IEvidenceStorage storage,
    TimeProvider clock)
{
    public async Task<EvidenceItem> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetEvidenceItemAsync(id, ct) ?? throw new EvidenceItemNotFoundException(id);

    public async Task<IReadOnlyList<CustodyEvent>> GetCustodyAsync(Guid id, CancellationToken ct)
    {
        var item = await GetAsync(id, ct);
        return await custodyLog.ListForEvidenceAsync(item.Id, item.CaseFileId, ct);
    }

    /// <summary>
    /// Opens the content for reading. Business rule 5: reading content creates a custody event
    /// (<c>Viewed</c> for previews, <c>Downloaded</c> otherwise). The event is committed before any
    /// byte is returned. Viewing is allowed on sealed case files.
    /// </summary>
    /// <param name="reason">Why the content is read, when it is not a person looking at it ("analysis").</param>
    /// <param name="recordAccess">
    /// False for follow-up HTTP Range requests, so a video player does not flood the log
    /// with one event per chunk.
    /// </param>
    public async Task<EvidenceContent> OpenContentAsync(
        Guid id, string actor, CustodyAction action, bool recordAccess, CancellationToken ct, string? reason = null)
    {
        if (action is not (CustodyAction.Viewed or CustodyAction.Downloaded))
        {
            throw new ArgumentOutOfRangeException(nameof(action), "Only Viewed and Downloaded read content.");
        }

        var item = await GetAsync(id, ct);
        var stream = await storage.OpenReadAsync(ContainerNaming.For(item.CaseFileId), item.BlobName, ct);
        try
        {
            if (recordAccess)
            {
                var details = new Dictionary<string, string> { ["sha256"] = item.Sha256.Value };
                if (reason is not null)
                {
                    details["reason"] = reason;
                }

                custodyLog.Record(CustodyEvent.Draft(item.CaseFileId, item.Id, actor, action, clock.GetUtcNow(), details));
                await repository.SaveChangesAsync(ct);
            }

            return new EvidenceContent(item, stream);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>Changes the custodian of an item and records a <c>Transferred</c> event.</summary>
    public async Task<EvidenceItem> TransferAsync(Guid id, string newCustodian, string actor, CancellationToken ct)
    {
        var item = await GetAsync(id, ct);
        var from = item.TransferTo(newCustodian);
        custodyLog.Record(CustodyEvent.Draft(
            item.CaseFileId, item.Id, actor, CustodyAction.Transferred, clock.GetUtcNow(),
            new Dictionary<string, string> { ["from"] = from, ["to"] = item.CurrentCustodian }));
        await repository.SaveChangesAsync(ct);
        return item;
    }
}

public sealed class CustodyUseCases(ICustodyLog custodyLog)
{
    public Task<ChainVerification> VerifyChainAsync(CancellationToken ct) => custodyLog.VerifyChainAsync(ct);
}
