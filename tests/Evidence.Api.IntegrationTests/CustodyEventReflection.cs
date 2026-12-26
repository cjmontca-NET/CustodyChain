using System.Reflection;
using Evidence.Domain;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// The attacker's toolbox: builds <see cref="CustodyEvent"/> instances from raw rows (the entity has private
/// setters on purpose) so a test can recompute hashes exactly as the system does.
/// </summary>
internal static class CustodyEventReflection
{
    public static CustodyEvent Rehydrate(
        long sequence, Guid id, Guid caseFileId, Guid? evidenceItemId, string actor,
        CustodyAction action, DateTimeOffset occurredAt, string detailsJson)
    {
        var e = (CustodyEvent)Activator.CreateInstance(typeof(CustodyEvent), nonPublic: true)!;
        Set(e, nameof(CustodyEvent.Sequence), sequence);
        Set(e, nameof(CustodyEvent.Id), id);
        Set(e, nameof(CustodyEvent.CaseFileId), caseFileId);
        Set(e, nameof(CustodyEvent.EvidenceItemId), evidenceItemId);
        Set(e, nameof(CustodyEvent.Actor), actor);
        Set(e, nameof(CustodyEvent.Action), action);
        Set(e, nameof(CustodyEvent.OccurredAt), occurredAt);
        Set(e, nameof(CustodyEvent.DetailsJson), detailsJson);
        return e;
    }

    /// <summary>The same event with another actor and predecessor, hash recomputed so it looks perfectly legitimate.</summary>
    public static CustodyEvent Forge(CustodyEvent original, string newActor, Sha256Hash previousHash)
    {
        var e = Rehydrate(
            original.Sequence, original.Id, original.CaseFileId, original.EvidenceItemId, newActor,
            original.Action, original.OccurredAt, original.DetailsJson);
        Set(e, nameof(CustodyEvent.PreviousHash), previousHash);
        Set(e, nameof(CustodyEvent.Hash), e.ComputeHash());
        return e;
    }

    private static void Set(CustodyEvent target, string property, object? value) =>
        typeof(CustodyEvent).GetProperty(property, BindingFlags.Instance | BindingFlags.Public)!.SetValue(target, value);
}
