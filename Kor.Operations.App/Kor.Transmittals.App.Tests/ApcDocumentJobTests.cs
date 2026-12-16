using System;
using Kor.Opportunities.Data.Portals;
using Kor.Opportunities.Worker.Services;
using Xunit;

namespace Kor.Operations.App.Tests;

// Pins which pursuits the APC document job fetches. Compares SQL text only: it does not renew a session or download (that is
// checked live on Banff Centre AB-2026-06968 after the first sign-in), and a change in APC's download route would not be caught here.
public sealed class ApcDocumentJobTests
{
    [Fact]
    public void Only_live_pursuits_not_already_supplied_by_bids_and_tenders_are_fetched_once_then_daily_until_the_deadline()
    {
        var sql = ApcDocumentJob.TargetsSql;
        Assert.Contains("e.Stage IN (1, 3)", sql);                                 // pursued: downloading puts KOR on a public list
        Assert.Contains("x.Url LIKE N'https://purchasing.alberta.ca/posting/AB-%'", sql);
        Assert.Contains("b.Portal = N'BIDSTENDERS' AND b.Succeeded = 1 AND b.FilesInPackage > 0", sql); // same tender, package already in
        Assert.Contains("last.LastAt IS NULL", sql);
        Assert.Contains("o.SubmissionDeadlineUtc > SYSDATETIMEOFFSET() AND last.LastAt < DATEADD(hour, -20", sql);
        Assert.Contains("f.Portal = N'APC' AND f.Succeeded = 1", sql);
    }

    // Board row 1572: 4,414 runs said "sign-in needed" and read as successful. These pin the pure parts only; that a held-back
    // document really turns a run red in JobRuns is proven live, not here.
    [Fact]
    public void A_document_on_the_posting_that_the_pursuit_does_not_hold_is_missing_whatever_its_letter_case()
    {
        ApcDocument[] posting = [new(Guid.NewGuid(), "RFP.pdf", 1), new(Guid.NewGuid(), "Addendum 1.pdf", 1)];
        Assert.Equal(["Addendum 1.pdf"], ApcDocumentJob.Missing(posting, ["rfp.PDF", "our notes.docx"]));
        Assert.Empty(ApcDocumentJob.Missing(posting, ["RFP.pdf", "addendum 1.pdf"]));
    }

    [Fact]
    public void The_message_names_the_document_the_pursuit_and_its_owner_and_says_when_the_list_could_not_be_read()
    {
        var banff = new ApcDocumentJob.OpenPursuit(1142, "https://purchasing.alberta.ca/posting/AB-2026-06968", "Banff Centre", "owner@example.com");
        var pool = new ApcDocumentJob.OpenPursuit(1163, "https://purchasing.alberta.ca/posting/AB-2026-06999", "Pool", null);
        var text = ApcDocumentJob.Describe([new(banff, ["Addendum 2.pdf"]), new(pool, null)]);
        Assert.Contains("Banff Centre (pursuit 1142, owner@example.com): Addendum 2.pdf", text);
        Assert.Contains("Pool (pursuit 1163, no owner): its document list could not be read", text);
        Assert.StartsWith("Sign in to APC", text);
        Assert.DoesNotContain("Sign in", ApcDocumentJob.Describe([new(pool, null)])); // signing in does not fix an unreadable list
    }

    [Fact]
    public void Only_pursuits_still_open_are_checked_for_held_back_documents()
    {
        Assert.Contains("e.Stage IN (1, 3)", ApcDocumentJob.OpenPursuitsSql);
        Assert.Contains("o.SubmissionDeadlineUtc > SYSDATETIMEOFFSET()", ApcDocumentJob.OpenPursuitsSql);
        Assert.Contains("b.Portal = N'BIDSTENDERS'", ApcDocumentJob.OpenPursuitsSql);
    }
}
