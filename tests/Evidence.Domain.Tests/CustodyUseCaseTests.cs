using Evidence.Application;
using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class CustodyUseCaseTests
{
    private static readonly Sha256Hash Hash = Sha256Hash.Parse(new string('d', 64));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (CaseFile Case, EvidenceItem Item) NewCaseWithItem()
    {
        var c = CaseFile.Create(CaseFileReference.Create(2027, 7), "Case", "ana", DateTimeOffset.UnixEpoch);
        return (c, c.AddEvidence("a.pdf", "application/pdf", 3, Hash, "ana", DateTimeOffset.UnixEpoch));
    }

    private static EvidenceUseCases Evidence(CaseFile c, FakeCustodyLog log, FakeRepository? repo = null, FakeStorage? storage = null) =>
        new(repo ?? new FakeRepository(c), log, storage ?? new FakeStorage(Hash), TimeProvider.System);

    [Theory]
    [InlineData(CustodyAction.Downloaded)]
    [InlineData(CustodyAction.Viewed)]
    public async Task Reading_content_records_the_event_before_returning_the_stream(CustodyAction action)
    {
        var (c, item) = NewCaseWithItem();
        var log = new FakeCustodyLog();
        var repo = new FakeRepository(c);

        await using var content = (await Evidence(c, log, repo).OpenContentAsync(item.Id, "bea", action, true, Ct)).Stream;

        var e = Assert.Single(log.Recorded);
        Assert.Equal(action, e.Action);
        Assert.Equal("bea", e.Actor);
        Assert.Equal(item.Id, e.EvidenceItemId);
        Assert.Equal(1, repo.Saves);
    }

    [Fact]
    public async Task Follow_up_range_requests_do_not_record_events()
    {
        var (c, item) = NewCaseWithItem();
        var log = new FakeCustodyLog();

        await using var content = (await Evidence(c, log).OpenContentAsync(
            item.Id, "bea", CustodyAction.Downloaded, recordAccess: false, Ct)).Stream;

        Assert.Empty(log.Recorded);
    }

    [Fact]
    public async Task Content_of_a_sealed_case_file_can_still_be_read_and_is_logged()
    {
        var (c, item) = NewCaseWithItem();
        c.Seal();
        var log = new FakeCustodyLog();

        await using var content = (await Evidence(c, log).OpenContentAsync(
            item.Id, "bea", CustodyAction.Viewed, true, Ct)).Stream;

        Assert.Single(log.Recorded);
    }

    [Fact]
    public async Task Only_viewed_and_downloaded_read_content()
    {
        var (c, item) = NewCaseWithItem();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Evidence(c, new FakeCustodyLog()).OpenContentAsync(item.Id, "bea", CustodyAction.Sealed, true, Ct));
    }

    [Fact]
    public async Task Unknown_evidence_is_reported()
    {
        var (c, _) = NewCaseWithItem();

        await Assert.ThrowsAsync<EvidenceItemNotFoundException>(() =>
            Evidence(c, new FakeCustodyLog()).OpenContentAsync(Guid.NewGuid(), "bea", CustodyAction.Viewed, true, Ct));
    }

    [Fact]
    public async Task Transfer_changes_the_custodian_and_records_from_and_to()
    {
        var (c, item) = NewCaseWithItem();
        var log = new FakeCustodyLog();

        var result = await Evidence(c, log).TransferAsync(item.Id, "  carlos ", "dana", Ct);

        Assert.Equal("carlos", result.CurrentCustodian);
        var e = Assert.Single(log.Recorded);
        Assert.Equal(CustodyAction.Transferred, e.Action);
        Assert.Equal("dana", e.Actor);
        Assert.Equal("ana", e.GetDetails()["from"]);
        Assert.Equal("carlos", e.GetDetails()["to"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ana")] // already the custodian
    public async Task Invalid_transfer_is_rejected_and_nothing_is_recorded(string newCustodian)
    {
        var (c, item) = NewCaseWithItem();
        var log = new FakeCustodyLog();
        var repo = new FakeRepository(c);

        await Assert.ThrowsAsync<InvalidCustodyTransferException>(() =>
            Evidence(c, log, repo).TransferAsync(item.Id, newCustodian, "dana", Ct));

        Assert.Empty(log.Recorded);
        Assert.Equal(0, repo.Saves);
        Assert.Equal("ana", item.CurrentCustodian);
    }

    [Fact]
    public async Task Sealing_records_a_case_level_event_and_blocks_new_evidence()
    {
        var (c, _) = NewCaseWithItem();
        var log = new FakeCustodyLog();
        var useCases = new CaseFileUseCases(new FakeRepository(c), log, TimeProvider.System);

        await useCases.SealAsync(c.Id, "dana", Ct);

        Assert.Equal(CaseFileStatus.Sealed, c.Status);
        var e = Assert.Single(log.Recorded);
        Assert.Equal(CustodyAction.Sealed, e.Action);
        Assert.Null(e.EvidenceItemId);
        Assert.Equal(c.Id, e.CaseFileId);
        Assert.Equal("1", e.GetDetails()["evidenceCount"]);
    }

    [Fact]
    public async Task Sealing_twice_is_rejected_and_logs_only_once()
    {
        var (c, _) = NewCaseWithItem();
        var log = new FakeCustodyLog();
        var useCases = new CaseFileUseCases(new FakeRepository(c), log, TimeProvider.System);
        await useCases.SealAsync(c.Id, "dana", Ct);

        await Assert.ThrowsAsync<CaseFileSealedException>(() => useCases.SealAsync(c.Id, "dana", Ct));

        Assert.Single(log.Recorded);
    }

    [Fact]
    public void Transfer_is_allowed_on_sealed_case_files()
    {
        // Rule 3 forbids new evidence and redactions; custody of existing items may still move.
        var (c, item) = NewCaseWithItem();
        c.Seal();

        Assert.Equal("ana", item.TransferTo("carlos"));
    }
}
