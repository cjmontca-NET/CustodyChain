using Evidence.Domain;

namespace Evidence.Application;

public sealed record UploadEvidenceCommand(
    Guid CaseFileId,
    string FileName,
    string ContentType,
    Stream Content,
    string Actor,
    string? ClientSha256);

/// <summary>
/// Business rules 1-3: the hash is computed server-side while streaming, duplicates in the
/// same case file are rejected, and sealed case files accept nothing.
/// </summary>
public sealed class UploadEvidenceUseCase(
    ICaseFileRepository repository,
    IEvidenceStorage storage,
    ICustodyLog custodyLog,
    TimeProvider clock)
{
    public async Task<EvidenceItem> ExecuteAsync(UploadEvidenceCommand command, CancellationToken ct)
    {
        var caseFile = await repository.GetAsync(command.CaseFileId, ct)
            ?? throw new CaseFileNotFoundException(command.CaseFileId);

        // Fail fast before streaming hundreds of MB into storage.
        if (caseFile.Status != CaseFileStatus.Open)
        {
            throw new CaseFileSealedException(caseFile.Reference.Value);
        }

        var container = ContainerNaming.For(caseFile.Id);
        var stored = await storage.StoreAsync(container, command.Content, ct);

        if (command.ClientSha256 is { } claimed
            && !string.Equals(claimed.Trim(), stored.Sha256.Value, StringComparison.OrdinalIgnoreCase))
        {
            await CleanUpIfUnreferencedAsync(caseFile, container, stored.Sha256, ct);
            throw new HashMismatchException(claimed, stored.Sha256.Value);
        }

        try
        {
            var now = clock.GetUtcNow();
            var item = caseFile.AddEvidence(
                command.FileName, command.ContentType, stored.SizeBytes, stored.Sha256, command.Actor, now);
            custodyLog.Record(CustodyEvent.Draft(
                caseFile.Id, item.Id, command.Actor, CustodyAction.Registered, now,
                new Dictionary<string, string>
                {
                    ["contentType"] = item.ContentType,
                    ["fileName"] = item.OriginalFileName,
                    ["sha256"] = item.Sha256.Value,
                    ["sizeBytes"] = item.SizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }));
            await repository.SaveChangesAsync(caseFile, ct);
            return item;
        }
        catch (DuplicateEvidenceException)
        {
            // The blob already belongs to the existing item (same container, same name): keep it.
            throw;
        }
        catch
        {
            await CleanUpIfUnreferencedAsync(caseFile, container, stored.Sha256, ct);
            throw;
        }
    }

    private async Task CleanUpIfUnreferencedAsync(
        CaseFile caseFile, string container, Sha256Hash hash, CancellationToken ct)
    {
        // Never delete a blob an existing evidence item points to.
        if (!caseFile.ContainsHash(hash))
        {
            await storage.DeleteAsync(container, hash.Value, CancellationToken.None);
        }
    }
}
