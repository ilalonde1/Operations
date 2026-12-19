#nullable enable
using System;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// F35 (audit 18 Dec), the app half: an empty PDF is refused in the client before the database is asked (db 206 refuses it in
/// the procedure too, once applied).
/// COVERS: the publish's drawings write refuses any drawing whose PDF is empty, naming it, before a connection is opened and before
/// the MASTER replacement runs; the single-drawing write (SetRenderedPdfAsync) refuses an empty PDF with words, not a database error.
/// DOES NOT COVER: the procedure (db 206, its own TEST probes); a non-empty payload that is not a PDF (still sent, as before).
/// A same-class fault it would NOT catch: a PDF that is not empty but has no page (it is sent and stored).
/// The connection string points at a port nothing listens on, so "refused before connecting" shows as the refusal, not a SqlException.
/// </summary>
public sealed class EmptyPdfRefusedTests
{
    private const string Nowhere = "Server=tcp:127.0.0.1,1;Database=x;Integrated Security=true;Connect Timeout=1;";

    [Fact]
    public async Task A_publish_with_an_empty_captured_pdf_is_refused_before_the_database_and_the_master_swap()
    {
        var replaced = false;
        var repo = new KorStandardsPromoterRepository(Nowhere);
        var drawings = new[]
        {
            new PublishedDrawingCapture("KOR-D-00001", new byte[] { 1, 2 }, new byte[] { 1 }, 10, 10),
            new PublishedDrawingCapture("KOR-D-00002", Array.Empty<byte>(), new byte[] { 1 }, 10, 10),
        };

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => repo.CommitPublishedDrawingsAsync(drawings, "test", "test", "test",
            () => { replaced = true; return null; }, _ => throw new Exception("No restore expected")));

        Assert.Contains("KOR-D-00002 is empty", refused.Message);
        Assert.DoesNotContain("KOR-D-00001", refused.Message);
        Assert.False(replaced);
    }

    [Fact]
    public async Task One_empty_pdf_is_refused_in_words_before_the_database()
    {
        var (ok, stored, message) = await new KorStandardsPromoterRepository(Nowhere).SetRenderedPdfAsync("detail", "KOR-D-00003", Array.Empty<byte>(), "test", "test");

        Assert.False(ok);
        Assert.False(stored);
        Assert.Equal("KOR-D-00003: the PDF is empty, so it was not stored.", message);
    }
}
