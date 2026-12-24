using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Evidence.Application;

namespace Evidence.Infrastructure.Storage;

/// <summary>
/// Azure Blob adapter (Azurite locally). The SHA-256 is unknown until the stream ends, so the
/// upload goes to a temporary blob first and is then copied server-side to its final name.
/// </summary>
internal sealed class AzureBlobEvidenceStorage(BlobServiceClient service) : IEvidenceStorage
{
    private const string IncomingPrefix = "incoming/";

    public async Task<StoredBlob> StoreAsync(string container, Stream content, CancellationToken ct)
    {
        var containerClient = service.GetBlobContainerClient(container);
        await containerClient.CreateIfNotExistsAsync(cancellationToken: ct);

        var temp = containerClient.GetBlobClient($"{IncomingPrefix}{Guid.NewGuid():N}");
        await using var hashing = new HashingReadStream(content);
        await temp.UploadAsync(hashing, overwrite: true, ct);

        var hash = hashing.GetHash();
        try
        {
            await PromoteAsync(temp, containerClient.GetBlobClient(hash.Value), ct);
        }
        finally
        {
            await temp.DeleteIfExistsAsync(cancellationToken: CancellationToken.None);
        }

        return new StoredBlob(hash, hashing.BytesRead);
    }

    /// <summary>
    /// Copies the temporary blob to its content-addressed name. Identical files uploaded at the same
    /// time target the same destination: a concurrent copy supersedes ours (Azurite) or makes ours fail
    /// with <c>PendingCopyOperation</c> (Azure). Both carry the same bytes, so we wait for whichever
    /// copy lands and only retry if none did.
    /// </summary>
    private static async Task PromoteAsync(BlobClient temp, BlobClient final, CancellationToken ct)
    {
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            if (await IsCompleteAsync(final, ct))
            {
                return;
            }

            try
            {
                var copy = await final.StartCopyFromUriAsync(temp.Uri, cancellationToken: ct);
                await copy.WaitForCompletionAsync(ct);
                return;
            }
            catch (Exception ex) when (
                attempt < maxAttempts
                && (ex is InvalidOperationException
                    || ex is RequestFailedException { ErrorCode: "PendingCopyOperation" }))
            {
                await WaitWhilePendingAsync(final, ct);
            }
        }
    }

    private static async Task<bool> IsCompleteAsync(BlobClient blob, CancellationToken ct)
    {
        try
        {
            var props = (await blob.GetPropertiesAsync(cancellationToken: ct)).Value;
            // A blob that was uploaded (not copied) has no copy id.
            return props.CopyId is null || props.CopyStatus == CopyStatus.Success;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return false;
        }
    }

    private static async Task WaitWhilePendingAsync(BlobClient blob, CancellationToken ct)
    {
        for (var i = 0; i < 100; i++)
        {
            try
            {
                var props = (await blob.GetPropertiesAsync(cancellationToken: ct)).Value;
                if (props.CopyId is null || props.CopyStatus != CopyStatus.Pending)
                {
                    return;
                }
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                return;
            }

            await Task.Delay(50, ct);
        }
    }

    public async Task<bool> ExistsAsync(string container, string blobName, CancellationToken ct) =>
        await service.GetBlobContainerClient(container).GetBlobClient(blobName).ExistsAsync(ct);

    public async Task<Stream> OpenReadAsync(string container, string blobName, CancellationToken ct) =>
        await service.GetBlobContainerClient(container).GetBlobClient(blobName)
            .OpenReadAsync(new BlobOpenReadOptions(allowModifications: false), ct);

    public async Task DeleteAsync(string container, string blobName, CancellationToken ct) =>
        await service.GetBlobContainerClient(container).GetBlobClient(blobName)
            .DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: ct);
}
