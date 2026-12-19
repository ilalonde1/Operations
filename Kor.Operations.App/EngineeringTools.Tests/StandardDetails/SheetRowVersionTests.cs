#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// F23 (audit 18 Dec), the app half of db 208: every save of an EXISTING sheet names the version it was loaded at.
/// COVERS: the @ExpectedRowVersion parameter (binary(8), only for an existing sheet, NULL when no version was read - the procedure
/// then refuses); the stale-save refusal (52046) in words; Save layout's plan saves each office sheet over the version the office
/// layout read. The composer's own use is ComposeGuideWindowTests.Update_in_set_names_the_version_it_opened_...
/// DOES NOT COVER: the procedure (db 208, its own probes; a release gate: the app's reads of RowVer/SheetRowVersion need 208).
/// A same-class fault it would NOT catch: a second writer of ProjectSheet that is not detail.SaveProjectSheet (none today).
/// </summary>
public sealed class SheetRowVersionTests
{
    private static readonly byte[] V7 = { 0, 0, 0, 0, 0, 0, 0, 7 };

    private static ProjectSheetSave Sheet(int? id, byte[]? version)
        => new(id, "TYPICAL", "D1.01", 914.4, 609.6, Array.Empty<ProjectPlacementPayload>(), version);

    [Fact]
    public void An_existing_sheet_sends_the_version_it_was_loaded_at_and_a_new_one_sends_none()
    {
        using var existing = new SqlCommand();
        KorStandardsPromoterRepository.AddExpectedRowVersion(existing, Sheet(70, V7));
        var p = existing.Parameters["@ExpectedRowVersion"];
        Assert.Equal(SqlDbType.Binary, p.SqlDbType);
        Assert.Equal(8, p.Size);
        Assert.Equal(V7, p.Value);

        using var unknown = new SqlCommand();
        KorStandardsPromoterRepository.AddExpectedRowVersion(unknown, Sheet(70, null));
        Assert.Equal(DBNull.Value, unknown.Parameters["@ExpectedRowVersion"].Value);

        using var added = new SqlCommand();
        KorStandardsPromoterRepository.AddExpectedRowVersion(added, Sheet(null, null));
        Assert.Empty(added.Parameters);
    }

    [Fact]
    public void A_stale_save_is_told_to_reload_and_other_refusals_keep_their_words()
    {
        Assert.StartsWith("This sheet was saved by someone else after you opened it, so nothing was saved.", KorStandardsPromoterRepository.SaveRefusal(52046, "raw"));
        Assert.Equal("SaveProjectSheet: only approved details ...", KorStandardsPromoterRepository.SaveRefusal(51974, "SaveProjectSheet: only approved details ..."));
        // review 5635: 208's other 52046 - no version sent at all - says so, not "saved by someone else"
        Assert.StartsWith("This sheet's version was not read when it was opened, so nothing was saved.", KorStandardsPromoterRepository.SaveRefusal(52046,
            "SaveProjectSheet: saving an existing sheet needs the version you loaded (@ExpectedRowVersion, the sheet's SheetRowVersion); reload the sheet and save again."));
    }

    [Fact]
    public void Save_layout_saves_each_office_sheet_over_the_version_it_read()
    {
        var office = new List<OfficeLayoutRow>
        {
            new(7, 70, "Typical", "D1.01", 1066.8, 762, 1, 101,
                new ProjectPlacementPayload("KOR-D-00001", 5, 20, 100, 80, null, null, 10, null, null, null, null), V7),
        };
        var read = new[] { new OfficeBuildPlacement("D1.01", 101, 10, 20, 100, 80, null, null, null) };

        var plan = OfficeLayoutSave.Plan(office, read, new Dictionary<long, string> { [101] = "KOR-D-00001" });

        var sheet = Assert.Single(plan.Sheets);
        Assert.Equal(V7, sheet.Sheet.ExpectedRowVersion);
    }
}
