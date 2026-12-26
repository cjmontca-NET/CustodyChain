using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class AnalysisProposalTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly Sha256Hash HashA = Sha256Hash.Parse(new string('a', 64));
    private static readonly Sha256Hash HashB = Sha256Hash.Parse(new string('b', 64));

    private static AnalysisProposal NewProposal(ProposalKind kind = ProposalKind.Classification, double confidence = 0.8) =>
        AnalysisProposal.Create(Guid.NewGuid(), Guid.NewGuid(), kind, """{"category":"Report"}""", confidence, "ines", Now);

    private static CaseFile NewCase() => CaseFile.Create(CaseFileReference.Create(2027, 7), "Case", "ines", Now);

    // ------------------------------------------------------------------ proposals

    [Fact]
    public void A_new_proposal_is_pending_and_has_no_decision()
    {
        var p = NewProposal();

        Assert.Equal(ProposalStatus.Pending, p.Status);
        Assert.Null(p.DecidedBy);
        Assert.Null(p.DecidedAt);
        Assert.Null(p.ResultEvidenceItemId);
        Assert.Equal("ines", p.ProposedBy);
    }

    [Theory]
    [InlineData(1.7, 1)]
    [InlineData(-1, 0)]
    [InlineData(double.NaN, 0)]
    public void Confidence_is_clamped(double raw, double expected) =>
        Assert.Equal(expected, NewProposal(confidence: raw).Confidence);

    [Fact]
    public void Approving_records_who_and_when_and_the_result()
    {
        var p = NewProposal(ProposalKind.Redaction);
        var derived = Guid.NewGuid();

        p.Approve("carmen", Now.AddHours(1), derived);

        Assert.Equal(ProposalStatus.Approved, p.Status);
        Assert.Equal("carmen", p.DecidedBy);
        Assert.Equal(Now.AddHours(1), p.DecidedAt);
        Assert.Equal(derived, p.ResultEvidenceItemId);
    }

    [Fact]
    public void A_proposal_can_be_decided_only_once()
    {
        var p = NewProposal();
        p.Approve("carmen", Now);

        Assert.Throws<ProposalNotPendingException>(() => p.Approve("someone-else", Now));
        Assert.Throws<ProposalNotPendingException>(() => p.Supersede(Now));
        Assert.Equal("carmen", p.DecidedBy);
    }

    [Fact]
    public void A_superseded_proposal_can_no_longer_be_approved()
    {
        var p = NewProposal();
        p.Supersede(Now);

        Assert.Equal(ProposalStatus.Superseded, p.Status);
        Assert.Throws<ProposalNotPendingException>(() => p.Approve("carmen", Now));
        Assert.Null(p.DecidedBy); // nobody decided: the system replaced it
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void The_approver_must_be_named(string approver) =>
        Assert.Throws<ArgumentException>(() => NewProposal().Approve(approver, Now));

    // ------------------------------------------------------------------ item

    [Fact]
    public void Classify_returns_the_previous_classification()
    {
        var item = NewCase().AddEvidence("a.txt", "text/plain", 1, HashA, "ines", Now);

        Assert.Null(item.Classify(" Report "));
        Assert.Equal("Report", item.Classification);
        Assert.Equal("Report", item.Classify("Invoice"));
        Assert.Equal("Invoice", item.Classification);
    }

    [Fact]
    public void Redaction_status_follows_the_proposal_and_never_loses_a_real_redaction()
    {
        var item = NewCase().AddEvidence("a.txt", "text/plain", 1, HashA, "ines", Now);
        Assert.Equal(RedactionStatus.None, item.RedactionStatus);

        item.MarkRedactionProposed();
        Assert.Equal(RedactionStatus.Proposed, item.RedactionStatus);

        item.ClearRedactionProposal();
        Assert.Equal(RedactionStatus.None, item.RedactionStatus);

        item.MarkRedacted();
        item.MarkRedactionProposed(); // a later proposal does not hide that a redacted copy exists
        item.ClearRedactionProposal();
        Assert.Equal(RedactionStatus.Redacted, item.RedactionStatus);
    }

    // ------------------------------------------------------------------ derived item

    [Fact]
    public void A_derived_item_is_new_points_to_the_original_and_leaves_it_untouched()
    {
        var c = NewCase();
        var original = c.AddEvidence("report.txt", "text/plain", 100, HashA, "ines", Now);

        var derived = c.AddDerivedEvidence(original, "report.redacted.txt", "text/plain", 80, HashB, "carmen", Now);

        Assert.NotEqual(original.Id, derived.Id);
        Assert.Equal(original.Id, derived.DerivedFromId);
        Assert.Equal(HashB, derived.Sha256);
        Assert.Equal(HashB.Value, derived.BlobName);
        Assert.Equal("carmen", derived.UploadedBy);
        Assert.Equal(2, c.Items.Count);
        Assert.Null(original.DerivedFromId);
        Assert.Equal(HashA, original.Sha256);
        Assert.Equal(100, original.SizeBytes);
    }

    [Fact]
    public void A_sealed_case_file_accepts_no_redactions()
    {
        var c = NewCase();
        var original = c.AddEvidence("report.txt", "text/plain", 100, HashA, "ines", Now);
        c.Seal();

        Assert.Throws<CaseFileSealedException>(() =>
            c.AddDerivedEvidence(original, "r.txt", "text/plain", 1, HashB, "carmen", Now));
        Assert.Single(c.Items);
    }

    [Fact]
    public void A_redacted_copy_identical_to_an_existing_item_is_a_duplicate()
    {
        var c = NewCase();
        var original = c.AddEvidence("report.txt", "text/plain", 100, HashA, "ines", Now);
        c.AddDerivedEvidence(original, "r.txt", "text/plain", 1, HashB, "carmen", Now);

        Assert.Throws<DuplicateEvidenceException>(() =>
            c.AddDerivedEvidence(original, "r2.txt", "text/plain", 1, HashB, "carmen", Now));
        // A redaction that changed nothing hashes like its original.
        Assert.Throws<DuplicateEvidenceException>(() =>
            c.AddDerivedEvidence(original, "r3.txt", "text/plain", 100, HashA, "carmen", Now));
    }

    [Fact]
    public void An_item_of_another_case_file_cannot_be_the_original()
    {
        var other = NewCase().AddEvidence("x.txt", "text/plain", 1, HashA, "ines", Now);

        Assert.Throws<ArgumentException>(() =>
            NewCase().AddDerivedEvidence(other, "r.txt", "text/plain", 1, HashB, "carmen", Now));
    }
}
