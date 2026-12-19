#nullable enable
using System;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Build 3 (#156970): a Reject needs a reason, and the reason reaches the history whole.
/// COVERS: blank, spaces-only and cancelled (null) reasons reject nothing; a reason is trimmed and kept to RejectReason.MaxLength; the
/// @Basis PromoteDetail is sent for a rejection carries the reason and, with the longest name (150) and the longest reason, still fits
/// @Basis's nvarchar(1000) (a longer value would be cut by the parameter, losing the end of the reason); the version comment fits
/// ApprovalRecords.Comment (2000).
/// DOES NOT COVER: the four windows' Reject clicks (main window detail / part / version, Registers) - each calls RejectReason.Ask and
/// returns on null (read in review, no window test); what the database writes (no SQL is run).
/// A same-class fault it would NOT catch: a fifth Reject path added later that does not ask.
/// </summary>
public sealed class RejectReasonTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n\t ")]
    public void No_reason_rejects_nothing(string? typed) => Assert.Null(RejectReason.Clean(typed));

    [Fact]
    public void A_reason_is_trimmed_and_kept_whole_in_the_basis_sent()
    {
        var reason = RejectReason.Clean("  Not our standard: the bolt gauge is wrong.  ");
        Assert.Equal("Not our standard: the bolt gauge is wrong.", reason);

        using var command = new SqlCommand();
        KorStandardsPromoterRepository.AddPromoteParameters(command, "KOR-D-01287", "rejected",
            RejectReason.Basis("Standard Details", "ilalonde@korstructural.com", reason!), "ilalonde@korstructural.com", null);
        Assert.Equal("Set to rejected in Standard Details by ilalonde@korstructural.com. Reason: Not our standard: the bolt gauge is wrong.",
            command.Parameters["@Basis"].Value);
    }

    [Fact]
    public void The_longest_reason_with_the_longest_name_fits_the_history()
    {
        var reason = RejectReason.Clean(new string('x', RejectReason.MaxLength + 50))!;
        Assert.Equal(RejectReason.MaxLength, reason.Length);
        using var sizes = new SqlCommand();
        KorStandardsPromoterRepository.AddPromoteParameters(sizes, "x", "rejected", "x", "x", null);
        var longestName = new string('n', sizes.Parameters["@ChangedBy"].Size); // the longest actor the procedure takes (150)
        var basis = RejectReason.Basis("Standard Details Registers", longestName, reason);
        using var command = new SqlCommand();
        KorStandardsPromoterRepository.AddPromoteParameters(command, "KOR-D-01287", "rejected", basis, "n", null);
        Assert.True(basis.Length <= command.Parameters["@Basis"].Size, $"{basis.Length} characters for a {command.Parameters["@Basis"].Size}-character @Basis");
        Assert.EndsWith(reason, basis, StringComparison.Ordinal);
        Assert.True(RejectReason.VersionComment(reason).Length <= 2000);
    }

    [Fact]
    public void The_question_names_what_is_rejected() => Assert.Equal(
        "Why is KOR-D-01287 — BASE PLATE rejected? A reason is required; it is kept in the history.",
        RejectReason.Question("KOR-D-01287 — BASE PLATE"));
}
