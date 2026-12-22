#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Kor.Operations.Data;
using Microsoft.Data.SqlClient;
using Serilog;

namespace Kor.Operations.StandardDetails;

internal sealed record PublishedDrawingCapture(string DetailNumber, byte[] Pdf, byte[] Png, int Width, int Height)
{
    /// <summary>F35 (audit 18 Dec): an empty PDF is never sent to be stored - it would overwrite the drawing already there (db 206 refuses it
    /// too, once applied). Refused before any connection is opened, naming every detail whose PDF is empty.</summary>
    internal static void RequireNoEmptyPdf(IReadOnlyList<PublishedDrawingCapture> drawings)
    {
        var empty = drawings.Where(d => d.Pdf is not { Length: > 0 }).Select(d => d.DetailNumber).ToList();
        if (empty.Count > 0)
            throw new InvalidOperationException($"The captured PDF of {string.Join(", ", empty)} is empty, so nothing was stored and the MASTER was not replaced. Nothing was published.");
    }
}
internal sealed class PublishRecoveryRequiredException : Exception
{
    internal PublishRecoveryRequiredException(string message, Exception inner) : base(message, inner) { }
}

internal sealed class KorStandardsPromoterRepository : IMasterPublishRecorder
{
    private readonly string _connectionString;

    internal KorStandardsPromoterRepository(string promoterConnectionString)
    {
        _connectionString = promoterConnectionString ?? throw new ArgumentNullException(nameof(promoterConnectionString));
    }

    // Use the existing governed setters in one transaction. A failed capture/replacement cannot
    // leave some catalogue drawings updated and others unchanged. The caller supplies the existing
    // master replacement and its compensating restore; no new catalogue or release store is involved.
    // A caller's connection and transaction may be passed (the live test, which always rolls back): the drawings are then
    // written in THAT transaction, which this method never commits or rolls back - the caller owns it.
    public async Task<string?> CommitPublishedDrawingsAsync(IReadOnlyList<PublishedDrawingCapture> drawings,
        string source, string changedBy, string basis, Func<string?> replaceMaster, Action<string?> restoreMaster,
        SqlConnection? connection = null, SqlTransaction? transaction = null)
    {
        PublishedDrawingCapture.RequireNoEmptyPdf(drawings);
        var ownsTransaction = transaction is null;
        await using var ownConnection = connection is null ? new SqlConnection(_connectionString) : null;
        var cn = connection ?? ownConnection!;
        if (ownConnection is not null) await cn.OpenAsync();
        await using var ownTx = ownsTransaction ? (SqlTransaction)await cn.BeginTransactionAsync() : null;
        var tx = transaction ?? ownTx!;
        string? backup = null;
        var replaced = false;
        var commitRequested = false;
        try
        {
            foreach (var drawing in drawings)
            {
                await using (var image = new SqlCommand("detail.SetRenderedImage", cn, tx))
                {
                    image.CommandType = CommandType.StoredProcedure;
                    image.CommandTimeout = SqlTimeouts.UiFacing;
                    AddGovernanceParameters(image, changedBy, basis);
                    AddNVarChar(image, "@EntityKind", 16, "detail");
                    AddNVarChar(image, "@EntityKey", 410, drawing.DetailNumber);
                    AddNVarChar(image, "@Source", 64, source);
                    image.Parameters.Add("@Png", SqlDbType.VarBinary, -1).Value = drawing.Png;
                    image.Parameters.Add("@Width", SqlDbType.Int).Value = drawing.Width;
                    image.Parameters.Add("@Height", SqlDbType.Int).Value = drawing.Height;
                    await image.ExecuteNonQueryAsync();
                }
                await using var pdf = new SqlCommand("detail.SetRenderedPdf", cn, tx);
                pdf.CommandType = CommandType.StoredProcedure;
                pdf.CommandTimeout = SqlTimeouts.UiFacing;
                AddGovernanceParameters(pdf, changedBy, basis);
                AddNVarChar(pdf, "@EntityKind", 16, "detail");
                AddNVarChar(pdf, "@EntityKey", 410, drawing.DetailNumber);
                pdf.Parameters.Add("@Pdf", SqlDbType.VarBinary, -1).Value = drawing.Pdf;
                var stored = pdf.Parameters.Add("@ReturnValue", SqlDbType.Int);
                stored.Direction = ParameterDirection.ReturnValue;
                await pdf.ExecuteNonQueryAsync();
                if (Convert.ToInt32(stored.Value) != 1)
                    throw new InvalidOperationException($"{drawing.DetailNumber}: the captured PDF was not stored.");
            }
            backup = replaceMaster();
            replaced = true;
            commitRequested = ownsTransaction;
            if (ownsTransaction) await tx.CommitAsync();
            return backup;
        }
        catch (Exception failure)
        {
            Exception? recoveryFailure = null;
            if (ownsTransaction)
            {
                try { await tx.RollbackAsync(); }
                catch (Exception ex) { recoveryFailure = ex; }
            }
            if (commitRequested && recoveryFailure is not null)
                throw new PublishRecoveryRequiredException("The database commit result could not be confirmed. The master and its backup are preserved; verify the catalogue before another publish.",
                    new AggregateException(failure, recoveryFailure));
            if (replaced)
            {
                try { restoreMaster(backup); }
                catch (Exception ex) { recoveryFailure = recoveryFailure is null ? ex : new AggregateException(recoveryFailure, ex); }
            }
            if (recoveryFailure is not null)
                throw new PublishRecoveryRequiredException("Publishing failed and recovery could not be confirmed. Check the preserved master backup and catalogue before retrying.",
                    new AggregateException(failure, recoveryFailure));
            throw;
        }
    }

    /// <param name="signature">F33 (db 210, NEEDS 210 when given): the content signature of the drawing being approved; sent as @Signature only
    /// when given (an approval without one is adopted at the next publish's capture).</param>
    internal async Task<(bool ok, string message)> PromoteAsync(string detailNumber, string toConfidence, string basis, string changedBy, string? signature = null)
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("detail.PromoteDetail", cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddPromoteParameters(cmd, detailNumber, toConfidence, basis, changedBy, signature);

            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
            {
                return (true, "Promotion completed.");
            }

            var resultDetailNumber = r.GetStringOrEmpty(1);
            var fromConfidence = r.GetStringOrEmpty(2);
            var resultToConfidence = r.GetStringOrEmpty(3);
            var changed = !r.IsDBNull(4) && r.GetBoolean(4);
            return (true, changed
                ? $"{resultDetailNumber} promoted from {fromConfidence} to {resultToConfidence}."
                : $"{resultDetailNumber} already {resultToConfidence}; no change needed.");
        }
        catch (SqlException ex)
        {
            return (false, ex.Message);
        }
    }

    internal static void AddPromoteParameters(SqlCommand cmd, string detailNumber, string toConfidence, string basis, string changedBy, string? signature)
    {
        AddNVarChar(cmd, "@DetailNumber", 24, detailNumber);
        AddNVarChar(cmd, "@ToConfidence", 32, toConfidence);
        AddNVarChar(cmd, "@Basis", 1000, basis);
        AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        if (signature is not null) cmd.Parameters.Add("@Signature", SqlDbType.Char, 64).Value = signature;
    }

    /// <summary>F33 (db 210, NEEDS 210): detail.CheckCapturedSignature. Its answer row: DetailNumber, Outcome, ... read by name.</summary>
    public async Task<CapturedSignatureCheck> CheckCapturedSignatureAsync(string detailNumber, string signature, string changedBy)
    {
        await using var cn = new SqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand("detail.CheckCapturedSignature", cn) { CommandType = CommandType.StoredProcedure, CommandTimeout = SqlTimeouts.UiFacing };
        AddNVarChar(cmd, "@DetailNumber", 24, detailNumber);
        cmd.Parameters.Add("@Signature", SqlDbType.Char, 64).Value = signature;
        AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) throw new InvalidOperationException($"CheckCapturedSignature returned no row for {detailNumber}; nothing was confirmed.");
        return new CapturedSignatureCheck(r.GetString(r.GetOrdinal("DetailNumber")), r.GetString(r.GetOrdinal("Outcome")));
    }

    // Parts share the details' confidence ladder: detail.PromoteComponent, keyed on (FamilyName, TypeName).
    internal async Task<(bool ok, string message)> PromoteComponentAsync(string familyName, string typeName, string toConfidence, string basis, string changedBy)
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("detail.PromoteComponent", cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddNVarChar(cmd, "@FamilyName", 200, familyName);
            AddNVarChar(cmd, "@TypeName", 200, typeName);
            AddNVarChar(cmd, "@ToConfidence", 32, toConfidence);
            AddNVarChar(cmd, "@Basis", 1000, basis);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);

            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
            {
                return (true, "Promotion completed.");
            }

            var fromConfidence = r.GetStringOrEmpty(1);
            var resultToConfidence = r.GetStringOrEmpty(2);
            var changed = !r.IsDBNull(3) && r.GetBoolean(3);
            var label = string.IsNullOrWhiteSpace(typeName) ? familyName : $"{familyName} / {typeName}";
            return (true, changed
                ? $"{label} promoted from {fromConfidence} to {resultToConfidence}."
                : $"{label} already {resultToConfidence}; no change needed.");
        }
        catch (SqlException ex)
        {
            return (false, ex.Message);
        }
    }

    internal async Task<(bool ok, bool stored, string message)> SetRenderedPdfAsync(string entityKind, string entityKey, byte[] pdf, string changedBy, string basis)
    {
        // F35: an empty PDF would overwrite the stored one; refused here, before the database is asked.
        if (pdf is not { Length: > 0 })
            return (false, false, $"{entityKey}: the PDF is empty, so it was not stored.");
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("detail.SetRenderedPdf", cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddGovernanceParameters(cmd, changedBy, basis);
            AddNVarChar(cmd, "@EntityKind", 16, entityKind);
            AddNVarChar(cmd, "@EntityKey", 410, entityKey);
            cmd.Parameters.Add("@Pdf", SqlDbType.VarBinary, -1).Value = pdf;
            var returnValue = cmd.Parameters.Add("@ReturnValue", SqlDbType.Int);
            returnValue.Direction = ParameterDirection.ReturnValue;

            await cmd.ExecuteNonQueryAsync();
            var affected = returnValue.Value is int value ? value : Convert.ToInt32(returnValue.Value ?? 0);
            return affected == 0
                ? (true, false, $"{entityKey}: no rendered image row exists yet.")
                : (true, true, "ok");
        }
        catch (SqlException ex)
        {
            return (false, false, ex.Message);
        }
    }

    internal async Task<(bool ok, string message)> SetDetailKindAsync(string detailNumber, string? kind, string changedBy, string basis)
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("detail.SetDetailKind", cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddGovernanceParameters(cmd, changedBy, basis);
            AddNVarChar(cmd, "@DetailNumber", 64, detailNumber);
            AddNVarChar(cmd, "@Kind", 16, kind ?? string.Empty);
            var returnValue = cmd.Parameters.Add("@ReturnValue", SqlDbType.Int);
            returnValue.Direction = ParameterDirection.ReturnValue;

            await cmd.ExecuteNonQueryAsync();
            var affected = returnValue.Value is int value ? value : Convert.ToInt32(returnValue.Value ?? 0);
            return affected == 0
                ? (false, $"Detail {detailNumber} was not found.")
                : (true, string.IsNullOrWhiteSpace(kind) ? $"{detailNumber} kind cleared." : $"{detailNumber} kind set to {kind}.");
        }
        catch (SqlException ex)
        {
            return (false, ex.Message);
        }
    }

    internal async Task<(bool ok, string message)> SetDetailIsSheetAsync(string detailNumber, bool isSheet, string changedBy, string basis)
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("detail.SetDetailIsSheet", cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddGovernanceParameters(cmd, changedBy, basis);
            AddNVarChar(cmd, "@DetailNumber", 64, detailNumber);
            cmd.Parameters.Add("@IsSheet", SqlDbType.Bit).Value = isSheet;
            var returnValue = cmd.Parameters.Add("@ReturnValue", SqlDbType.Int);
            returnValue.Direction = ParameterDirection.ReturnValue;

            await cmd.ExecuteNonQueryAsync();
            var affected = returnValue.Value is int value ? value : Convert.ToInt32(returnValue.Value ?? 0);
            return affected == 0
                ? (false, $"Detail {detailNumber} was not found.")
                : (true, isSheet ? $"{detailNumber} moved to Sheets." : $"{detailNumber} moved to Details.");
        }
        catch (SqlException ex)
        {
            return (false, ex.Message);
        }
    }

    internal async Task<(bool ok, string message)> SetDetailTypeAsync(string detailNumber, string detailType, string changedBy, string basis)
    {
        var (kind, isSheet, display) = DetailTypeFields(detailType);
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            using var tx = cn.BeginTransaction();

            var kindAffected = await ExecuteSetDetailKindAsync(cn, tx, detailNumber, kind, changedBy, basis);
            if (kindAffected == 0)
            {
                tx.Rollback();
                return (false, $"Detail {detailNumber} was not found.");
            }

            var sheetAffected = await ExecuteSetDetailIsSheetAsync(cn, tx, detailNumber, isSheet, changedBy, basis);
            if (sheetAffected == 0)
            {
                tx.Rollback();
                return (false, $"Detail {detailNumber} was not found.");
            }

            tx.Commit();
            return (true, $"{detailNumber} type set to {display}.");
        }
        catch (SqlException ex)
        {
            return (false, ex.Message);
        }
    }

    private static (string Kind, bool IsSheet, string Display) DetailTypeFields(string detailType)
        => detailType switch
        {
            "custom" => ("custom", false, "Custom detail"),
            "note-schedule" => ("general-note", true, "Note / schedule"),
            _ => ("typical", false, "Typical detail")
        };

    private static async Task<int> ExecuteSetDetailKindAsync(SqlConnection cn, SqlTransaction tx, string detailNumber, string kind, string changedBy, string basis)
    {
        await using var cmd = new SqlCommand("detail.SetDetailKind", cn, tx);
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddGovernanceParameters(cmd, changedBy, basis);
        AddNVarChar(cmd, "@DetailNumber", 64, detailNumber);
        AddNVarChar(cmd, "@Kind", 16, kind);
        var returnValue = cmd.Parameters.Add("@ReturnValue", SqlDbType.Int);
        returnValue.Direction = ParameterDirection.ReturnValue;

        await cmd.ExecuteNonQueryAsync();
        return returnValue.Value is int value ? value : Convert.ToInt32(returnValue.Value ?? 0);
    }

    private static async Task<int> ExecuteSetDetailIsSheetAsync(SqlConnection cn, SqlTransaction tx, string detailNumber, bool isSheet, string changedBy, string basis)
    {
        await using var cmd = new SqlCommand("detail.SetDetailIsSheet", cn, tx);
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.CommandTimeout = SqlTimeouts.UiFacing;
        AddGovernanceParameters(cmd, changedBy, basis);
        AddNVarChar(cmd, "@DetailNumber", 64, detailNumber);
        cmd.Parameters.Add("@IsSheet", SqlDbType.Bit).Value = isSheet;
        var returnValue = cmd.Parameters.Add("@ReturnValue", SqlDbType.Int);
        returnValue.Direction = ParameterDirection.ReturnValue;

        await cmd.ExecuteNonQueryAsync();
        return returnValue.Value is int value ? value : Convert.ToInt32(returnValue.Value ?? 0);
    }

    // ------------------------------------------------------------------------------------ intake
    // Everything above this line edits a detail that already exists. Until migration 102 there was
    // nothing below it: the catalogue could be curated but never added to, and all 612 rows carried
    // CreatedBy = 'mint-018 (matcher collapse)' from the August crawl.

    internal const string AddRefused = "The catalogue did not accept this drawing. Press Reload and try again. No number was used.";
    internal const string AddNotConfirmed = "The catalogue did not confirm the new number. Press Reload: if the drawing is gone from the list, it was added.";

    /// <summary>
    /// Mints the next KOR-D number and binds it to a Revit drafting view, in one act. The detail and
    /// its occurrence are written together because every consumer joins them — a detail with no
    /// occurrence exists in the register and nowhere a drafter can reach.
    /// </summary>
    internal async Task<(bool ok, string detailNumber, string message)> AddDetailAsync(
        NewDetailRequest request, string changedBy, string basis)
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand("detail.AddDetail", cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            AddGovernanceParameters(cmd, changedBy, basis);
            AddNVarChar(cmd, "@Title", 400, request.Title);
            AddNVarChar(cmd, "@Discipline", 32, request.Discipline ?? string.Empty);
            AddNVarChar(cmd, "@Kind", 16, request.Kind ?? string.Empty);
            cmd.Parameters.Add("@IsSheet", SqlDbType.Bit).Value = request.IsSheet;
            AddNVarChar(cmd, "@DocumentName", 260, request.DocumentName);
            cmd.Parameters.Add("@ViewElementId", SqlDbType.BigInt).Value = request.ViewElementId;
            AddNVarChar(cmd, "@ViewName", 400, request.ViewName);
            AddNVarChar(cmd, "@ViewKind", 32, request.ViewKind);

            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
            {
                return (false, string.Empty, AddNotConfirmed);
            }

            var number = r.GetStringOrEmpty(0);
            return (true, number, $"{number} added. It is not approved yet.");
        }
        catch (SqlException ex)
        {
            // 50000 is the procedure's own refusal, raised before anything is written; any other error (a timeout, a lost
            // connection) does not say whether the number was used.
            Log.Warning(ex, "Standard Details: detail.AddDetail did not add a detail.");
            return (false, string.Empty, ex.Number == 50000 ? AddRefused : AddNotConfirmed);
        }
    }

    /// <summary>Retires a detail. The reason is not optional — see KOR-D-00003.</summary>
    internal async Task<(bool ok, string message)> RetireDetailAsync(string detailNumber, string reason, string changedBy)
        => await CallAndReportAsync("detail.RetireDetail", $"{detailNumber} retired.", cmd =>
        {
            AddNVarChar(cmd, "@DetailNumber", 24, detailNumber);
            AddNVarChar(cmd, "@Reason", 400, reason);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        });

    internal async Task<(bool ok, string message)> RestoreDetailAsync(string detailNumber, string basis, string changedBy)
        => await CallAndReportAsync("detail.RestoreDetail", $"{detailNumber} restored.", cmd =>
        {
            AddNVarChar(cmd, "@DetailNumber", 24, detailNumber);
            AddNVarChar(cmd, "@Basis", 1000, basis);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        });

    /// <summary>
    /// Kind and IsSheet had setters; the title and the discipline did not, so a typo in either was
    /// an sa job. Pass null to leave a field alone; pass "" for the discipline to clear it.
    /// </summary>
    internal async Task<(bool ok, string message)> SetDetailTitleDisciplineAsync(
        string detailNumber, string? title, string? discipline, string changedBy, string basis)
        => await CallAndReportAsync("detail.SetDetailTitleDiscipline", $"{detailNumber} updated.", cmd =>
        {
            AddGovernanceParameters(cmd, changedBy, basis);
            AddNVarChar(cmd, "@DetailNumber", 24, detailNumber);
            AddNVarChar(cmd, "@Title", 400, title ?? string.Empty);
            // NOT AddNVarChar: it folds "" to NULL, and here the two mean different things —
            // NULL leaves the discipline as it is, "" clears it.
            AddNVarCharDistinguishingEmpty(cmd, "@Discipline", 32, discipline);
        });

    // -------------------------------------------------------------------------- proposals (db 211, row 10369)

    /// <summary>What a proposal action says before db 211 is installed (the procedure is not there yet): a plain message, not SQL's.</summary>
    internal const string ProposalsNotInstalled = KorStandardsReadRepository.ProposalsNotInstalled + " Nothing was sent.";

    /// <summary>Row 10369: a new detail (detailNumber null) or a change to a live detail, through detail.ProposeDetail.</summary>
    internal async Task<(bool ok, string message)> ProposeDetailAsync(string? detailNumber, string title, string? setName, string drawingAt, string why, string changedBy)
        => InWords("Proposal sent to the gatekeeper.", await CallAndReportAsync("detail.ProposeDetail", "Proposal sent to the gatekeeper.", cmd =>
        {
            AddNVarChar(cmd, "@Kind", 8, detailNumber is null ? "new" : "change");
            AddNVarChar(cmd, "@DetailNumber", 24, detailNumber ?? string.Empty);
            AddNVarChar(cmd, "@Title", 200, title);
            AddNVarChar(cmd, "@SetName", 100, setName ?? string.Empty);
            AddNVarChar(cmd, "@DrawingAt", 1000, drawingAt);
            AddNVarChar(cmd, "@Why", 1000, why);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        }));

    /// <summary>Accepts or declines an open proposal through detail.DecideProposal (a decline needs its reason; an accepted NEW one may name
    /// the detail Add detail made; an accepted change only records who and when, Ian #157063).</summary>
    internal async Task<(bool ok, string message)> DecideProposalAsync(int proposalId, bool accept, string? reason, string? addedDetailNumber, string changedBy)
        => InWords(accept ? "Proposal accepted." : "Proposal declined.", await CallAndReportAsync("detail.DecideProposal", "", cmd =>
        {
            cmd.Parameters.Add("@ProposalId", SqlDbType.Int).Value = proposalId;
            AddNVarChar(cmd, "@Outcome", 10, accept ? "accepted" : "declined");
            AddNVarChar(cmd, "@Reason", 700, reason ?? string.Empty);
            AddNVarChar(cmd, "@DetailNumber", 24, addedDetailNumber ?? string.Empty);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        }));

    /// <summary>A proposal call's result in words: the procedures return the proposal row (not a count and a message, as
    /// CallAndReportAsync otherwise reads), so success says <paramref name="done"/>; a missing procedure (db 211 not installed,
    /// SQL error 2812) says <see cref="ProposalsNotInstalled"/>; any other refusal keeps the procedure's own words.</summary>
    internal static (bool ok, string message) InWords(string done, (bool ok, string message) result)
        => result.ok ? (true, done)
            : result.message.Contains("Could not find stored procedure", StringComparison.OrdinalIgnoreCase) ? (false, ProposalsNotInstalled)
            : result;

    /// <summary>Upsert on (DocumentName, ViewElementId). N06 (audit 18 Dec): NOT a rename - detail.RecordOccurrence (db 102) also writes
    /// SizeToken, ViewGroup, DrawingType and OnSheet, NULL here, so a renamed view re-bound through it leaves its sheet. Publish no longer
    /// offers that re-bind; a rename-only procedure is KOR.Drafter's (after the pilot).</summary>
    internal async Task<(bool ok, string message)> RecordOccurrenceAsync(
        string documentName, long viewElementId, string viewName, string viewKind,
        string? detailNumber, string changedBy, string basis)
        => await CallAndReportAsync("detail.RecordOccurrence", "Occurrence recorded.", cmd =>
        {
            AddGovernanceParameters(cmd, changedBy, basis);
            AddNVarChar(cmd, "@DocumentName", 260, documentName);
            cmd.Parameters.Add("@ViewElementId", SqlDbType.BigInt).Value = viewElementId;
            AddNVarChar(cmd, "@ViewName", 400, viewName);
            AddNVarChar(cmd, "@ViewKind", 32, viewKind);
            AddNVarChar(cmd, "@DetailNumber", 24, detailNumber ?? string.Empty);
        });

    internal async Task<(bool ok, string message)> RemoveOccurrenceAsync(
        string documentName, long viewElementId, string basis, string changedBy)
        => await CallAndReportAsync("detail.RemoveOccurrence", "Occurrence removed.", cmd =>
        {
            AddNVarChar(cmd, "@DocumentName", 260, documentName);
            cmd.Parameters.Add("@ViewElementId", SqlDbType.BigInt).Value = viewElementId;
            AddNVarChar(cmd, "@Basis", 1000, basis);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        });

    /// <summary>
    /// The shape every intake proc shares: it returns RowsAffected first, and a Message second when
    /// it has something more specific to say than "done". Zero rows is reported as a failure — the
    /// proc found nothing to change, and telling the gatekeeper it worked would be a lie.
    /// </summary>
    private async Task<(bool ok, string message)> CallAndReportAsync(
        string proc, string successMessage, Action<SqlCommand> bind)
    {
        try
        {
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            await using var cmd = new SqlCommand(proc, cn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.CommandTimeout = SqlTimeouts.UiFacing;
            bind(cmd);

            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
            {
                return (true, successMessage);
            }

            var affected = r.IsDBNull(0) ? 0 : r.GetInt32(0);
            var reported = r.FieldCount > 1 && !r.IsDBNull(1) ? r.GetString(1) : null;
            return affected > 0
                ? (true, reported ?? successMessage)
                : (false, reported ?? "Nothing was changed.");
        }
        catch (SqlException ex)
        {
            return (false, ex.Message);
        }
    }

    // -------------------------------------------------------------------------- project detail sets (db 197/198/200)
    // Every write goes through the five procedures; a refusal (THROW 5197x) comes back as its own message, unchanged, so
    // the user reads what the database said - e.g. "SaveProjectSheet: only approved details can go on a project sheet;
    // not approved: KOR-D-...". Each method can join a caller's transaction (the rolled-back live test does).

    /// <summary>
    /// Saves one composed sheet into a set, creating or updating the set first when asked, in ONE transaction: a sheet
    /// the database refuses (an unapproved detail refuses the whole sheet, 51974) leaves no empty new set behind.
    /// </summary>
    internal async Task<ProjectSheetSaveResult> SaveSetAndSheetAsync(
        ProjectSetSave? set, int? existingSetId, ProjectSheetSave sheet, string changedBy,
        SqlConnection? connection = null, SqlTransaction? transaction = null)
    {
        if (set is null && existingSetId is null)
        {
            return new ProjectSheetSaveResult(false, "Pick a set or name a new one.", null, null);
        }

        var own = connection is null;
        var cn = connection ?? new SqlConnection(_connectionString);
        SqlTransaction? tx = transaction;
        try
        {
            if (own) await cn.OpenAsync();
            if (tx is null) tx = (SqlTransaction)await cn.BeginTransactionAsync();
            var setId = existingSetId;
            if (set is not null)
            {
                setId = await ExecSaveProjectSetAsync(cn, tx, set, changedBy);
            }

            var (sheetId, rowVersion, jobTitles) = await ExecSaveProjectSheetAsync(cn, tx, setId!.Value, sheet, changedBy);
            if (transaction is null) await tx.CommitAsync();
            return new ProjectSheetSaveResult(true, $"Saved \"{sheet.SheetName}\" ({StandardDetailsWindow.Plural(sheet.Placements.Count, "detail")}) to the set.", setId, sheetId, rowVersion, jobTitles);
        }
        catch (SqlException ex)
        {
            if (transaction is null && tx is not null)
            {
                try { await tx.RollbackAsync(); } catch (InvalidOperationException) { /* already rolled back by the server */ }
            }

            return new ProjectSheetSaveResult(false, SaveRefusal(ex.Number, ex.Message), null, null);
        }
        finally
        {
            if (transaction is null && tx is not null) await tx.DisposeAsync();
            if (own) await cn.DisposeAsync();
        }
    }

    internal Task<(bool ok, string message, int? setId)> SaveProjectSetAsync(ProjectSetSave set, string changedBy,
        SqlConnection? connection = null, SqlTransaction? transaction = null)
        => RunProjectAsync(connection, transaction, async (cn, tx) =>
        {
            var id = await ExecSaveProjectSetAsync(cn, tx, set, changedBy);
            return (true, $"Saved set \"{set.Name}\".", (int?)id);
        }, message => (false, message, null));

    internal Task<(bool ok, string message)> RetireProjectSetAsync(int projectSetId, string reason, string changedBy,
        SqlConnection? connection = null, SqlTransaction? transaction = null)
        => RunProjectAsync(connection, transaction, async (cn, tx) =>
        {
            await using var cmd = ProjectCommand("detail.RetireProjectSet", cn, tx);
            cmd.Parameters.Add("@ProjectSetId", SqlDbType.Int).Value = projectSetId;
            AddNVarChar(cmd, "@Reason", 800, reason);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
            await cmd.ExecuteNonQueryAsync();
            return (true, "Set retired.");
        }, message => (false, message));

    internal Task<(bool ok, string message)> RemoveProjectSheetAsync(int projectSheetId, string changedBy,
        SqlConnection? connection = null, SqlTransaction? transaction = null)
        => RunProjectAsync(connection, transaction, async (cn, tx) =>
        {
            await using var cmd = ProjectCommand("detail.RemoveProjectSheet", cn, tx);
            cmd.Parameters.Add("@ProjectSheetId", SqlDbType.Int).Value = projectSheetId;
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
            await cmd.ExecuteNonQueryAsync();
            return (true, "Sheet removed from the set.");
        }, message => (false, message));

    /// <summary>The order names EVERY live sheet of the set exactly once (the procedure refuses anything else).</summary>
    internal Task<(bool ok, string message)> ReorderProjectSheetsAsync(int projectSetId, IReadOnlyList<int> sheetIds, string changedBy,
        SqlConnection? connection = null, SqlTransaction? transaction = null)
        => RunProjectAsync(connection, transaction, async (cn, tx) =>
        {
            await using var cmd = ProjectCommand("detail.ReorderProjectSheets", cn, tx);
            cmd.Parameters.Add("@ProjectSetId", SqlDbType.Int).Value = projectSetId;
            cmd.Parameters.Add("@SheetIds", SqlDbType.NVarChar, -1).Value = ProjectSetPayload.BuildSheetOrderJson(sheetIds);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
            await cmd.ExecuteNonQueryAsync();
            return (true, "Sheet order saved.");
        }, message => (false, message));

    private async Task<T> RunProjectAsync<T>(SqlConnection? connection, SqlTransaction? transaction,
        Func<SqlConnection, SqlTransaction?, Task<T>> body, Func<string, T> refused)
    {
        try
        {
            if (connection is not null) return await body(connection, transaction);
            await using var cn = new SqlConnection(_connectionString);
            await cn.OpenAsync();
            return await body(cn, null);
        }
        catch (SqlException ex)
        {
            return refused(ex.Message);
        }
    }

    /// <summary>
    /// Records what a build left on the office sheets (detail.RecordOfficeBuild, db 201): kind 'publish' after a MASTER is
    /// replaced, 'save-layout' when the gatekeeper brings a Revit edit back (row 9671). The database refuses an empty build,
    /// a view listed twice on a sheet and any other kind, in its own words, which come back unchanged as the message.
    /// Joins a caller's transaction when given one (the live test, which always rolls back).
    /// </summary>
    /// With <paramref name="hashes"/> (row 9674, db 203) the build also records the MASTER, AUTHORING and catalogue sha256 it was
    /// made from; a null value is stored as NULL. Without them (Save layout) the parameters are not sent and the columns stay NULL.
    /// With them it also sends each file's size and write time (db 205; NEEDS 205 - before it the procedure has no such parameters
    /// and refuses the call), NULL where the stamp or that file's hash is not known.
    public Task<OfficeBuildRecordResult> RecordOfficeBuildAsync(string kind, string document, IReadOnlyList<OfficeBuildPlacement> placements,
        string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null, OfficeBuildHashes? hashes = null)
        => RunProjectAsync(connection, transaction, async (cn, tx) =>
        {
            await using var cmd = ProjectCommand("detail.RecordOfficeBuild", cn, tx);
            AddNVarChar(cmd, "@Kind", 16, kind);
            AddNVarChar(cmd, "@Document", 260, document);
            cmd.Parameters.Add("@Placements", SqlDbType.NVarChar, -1).Value = OfficeBuildPayload.ToRecordJson(placements);
            AddNVarChar(cmd, "@Note", 800, note ?? string.Empty);
            AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
            if (hashes is not null)
            {
                cmd.Parameters.Add("@MasterSha256", SqlDbType.Char, 64).Value = (object?)hashes.MasterSha256 ?? DBNull.Value;
                cmd.Parameters.Add("@AuthoringSha256", SqlDbType.Char, 64).Value = (object?)hashes.AuthoringSha256 ?? DBNull.Value;
                cmd.Parameters.Add("@CatalogueSha256", SqlDbType.Char, 64).Value = (object?)hashes.CatalogueSha256 ?? DBNull.Value;
                // db 205: each file's size and write time beside its hash - only beside it (the procedure refuses a stamp without one).
                var master = hashes.MasterSha256 is null ? null : hashes.MasterStamp;
                var authoring = hashes.AuthoringSha256 is null ? null : hashes.AuthoringStamp;
                cmd.Parameters.Add("@MasterLength", SqlDbType.BigInt).Value = (object?)master?.Length ?? DBNull.Value;
                cmd.Parameters.Add("@MasterWrittenUtc", SqlDbType.DateTime2).Value = (object?)master?.WrittenUtc ?? DBNull.Value;
                cmd.Parameters.Add("@AuthoringLength", SqlDbType.BigInt).Value = (object?)authoring?.Length ?? DBNull.Value;
                cmd.Parameters.Add("@AuthoringWrittenUtc", SqlDbType.DateTime2).Value = (object?)authoring?.WrittenUtc ?? DBNull.Value;
                foreach (var name in new[] { "@MasterWrittenUtc", "@AuthoringWrittenUtc" }) cmd.Parameters[name].Scale = 7; // the 100 ns tick survives
            }
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
                return new OfficeBuildRecordResult(false, "RecordOfficeBuild returned no row; the build was not confirmed.", null);
            // The procedure's confirmation row (db 201): Id, Kind, Document, Placements, BuiltBy, BuiltAtUtc - read by name.
            var id = r.GetInt32(r.GetOrdinal("Id"));
            return new OfficeBuildRecordResult(true, $"Recorded build {id} ({r.GetInt32(r.GetOrdinal("Placements"))} placements).", id);
        }, message => new OfficeBuildRecordResult(false, message, null));

    /// <summary>
    /// SAVE LAYOUT's write (row 9671), in ONE transaction: each changed office sheet through detail.SaveProjectSheet (every placement
    /// of the sheet, the moved ones updated), then the MASTER's read as a 'save-layout' build (detail.RecordOfficeBuild), so the next
    /// publish's drift check compares the MASTER with what it holds now. Any refusal rolls all of it back and comes back as its message.
    /// Joins a caller's transaction when given one (the 302N proof, which always rolls back).
    /// </summary>
    public async Task<OfficeBuildRecordResult> SaveOfficeLayoutAsync(IReadOnlyList<OfficeLayoutSheetSave> sheets, string document,
        IReadOnlyList<OfficeBuildPlacement> read, string? note, string changedBy, SqlConnection? connection = null, SqlTransaction? transaction = null)
    {
        var own = connection is null;
        var cn = connection ?? new SqlConnection(_connectionString);
        SqlTransaction? tx = transaction;
        try
        {
            if (own) await cn.OpenAsync();
            if (tx is null) tx = (SqlTransaction)await cn.BeginTransactionAsync();
            foreach (var sheet in sheets)
                await ExecSaveProjectSheetAsync(cn, tx, sheet.SetId, sheet.Sheet, changedBy);
            var recorded = await RecordOfficeBuildAsync("save-layout", document, read, note, changedBy, cn, tx);
            if (!recorded.Ok)
            {
                if (transaction is null) await tx.RollbackAsync();
                return recorded;
            }

            if (transaction is null) await tx.CommitAsync();
            return recorded;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // A procedure's refusal (SqlException) or a procedure that confirmed nothing (ExecSaveProjectSheetAsync's
            // InvalidOperationException): rolled back and returned as the message, never half-written.
            if (transaction is null && tx is not null)
            {
                try { await tx.RollbackAsync(); } catch (InvalidOperationException) { /* already rolled back by the server */ }
            }

            return new OfficeBuildRecordResult(false, ex is SqlException sql ? SaveRefusal(sql.Number, sql.Message) : ex.Message, null);
        }
        finally
        {
            if (transaction is null && tx is not null) await tx.DisposeAsync();
            if (own) await cn.DisposeAsync();
        }
    }

    private static SqlCommand ProjectCommand(string proc, SqlConnection cn, SqlTransaction? tx)
        => new(proc, cn, tx) { CommandType = CommandType.StoredProcedure, CommandTimeout = SqlTimeouts.UiFacing };

    private static async Task<int> ExecSaveProjectSetAsync(SqlConnection cn, SqlTransaction? tx, ProjectSetSave set, string changedBy)
    {
        await using var cmd = ProjectCommand("detail.SaveProjectSet", cn, tx);
        cmd.Parameters.Add("@ProjectSetId", SqlDbType.Int).Value = set.ProjectSetId is { } id ? id : DBNull.Value;
        AddNVarChar(cmd, "@JobNumber", 32, set.JobNumber);
        AddNVarChar(cmd, "@Name", 200, set.Name);
        AddNVarChar(cmd, "@Instructions", 4000, set.Instructions ?? string.Empty);
        AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        AddNVarChar(cmd, "@Owner", 8, set.Owner);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) throw new InvalidOperationException("SaveProjectSet returned no row; nothing was confirmed.");
        return r.GetInt32(0);
    }

    /// <summary>F23 (db 208): the procedure's stale-save refusal (52046), in the words a person acts on; every other refusal unchanged.</summary>
    internal const int StaleSheet = 52046;

    internal const string StaleSheetWords = "This sheet was saved by someone else after you opened it, so nothing was saved. "
        + "Pick it in the list and click Edit sheet to load it as it is now, then make your change again.";

    /// <summary>Review 5635: 208 raises 52046 for two causes - a stale version, and no version at all ("needs the version you loaded").</summary>
    internal const string NoSheetVersionWords = "This sheet's version was not read when it was opened, so nothing was saved. "
        + "Pick it in the list and click Edit sheet to load it again, then make your change again.";

    internal static string SaveRefusal(int number, string message)
        => number != StaleSheet ? message
            : message.Contains("needs the version you loaded", StringComparison.OrdinalIgnoreCase) ? NoSheetVersionWords : StaleSheetWords;

    /// <summary>The @ExpectedRowVersion parameter (F23): binary(8), sent only for an existing sheet - the version it was loaded at, or NULL
    /// when none was read (the procedure then refuses, 52046: never a save over an unknown version).</summary>
    internal static void AddExpectedRowVersion(SqlCommand cmd, ProjectSheetSave sheet)
    {
        if (sheet.ProjectSheetId is null) return;
        var p = cmd.Parameters.Add("@ExpectedRowVersion", SqlDbType.Binary, 8);
        p.Value = sheet.ExpectedRowVersion is { Length: 8 } v ? v : DBNull.Value;
    }

    private static async Task<(int Id, byte[]? RowVersion, int? JobTitles)> ExecSaveProjectSheetAsync(SqlConnection cn, SqlTransaction? tx, int setId, ProjectSheetSave sheet, string changedBy)
    {
        await using var cmd = ProjectCommand("detail.SaveProjectSheet", cn, tx);
        AddExpectedRowVersion(cmd, sheet); // F23, NEEDS db 208 (before it the procedure has no such parameter)
        cmd.Parameters.Add("@ProjectSetId", SqlDbType.Int).Value = setId;
        cmd.Parameters.Add("@ProjectSheetId", SqlDbType.Int).Value = sheet.ProjectSheetId is { } id ? id : DBNull.Value;
        AddNVarChar(cmd, "@SheetName", 200, sheet.SheetName);
        AddNVarChar(cmd, "@SheetNumber", 64, sheet.SheetNumber ?? string.Empty);
        AddMm(cmd, "@WidthMm", sheet.WidthMm);
        AddMm(cmd, "@HeightMm", sheet.HeightMm);
        cmd.Parameters.Add("@Placements", SqlDbType.NVarChar, -1).Value = ProjectSetPayload.BuildPlacementsJson(sheet.Placements);
        AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) throw new InvalidOperationException("SaveProjectSheet returned no row; nothing was confirmed.");
        var version = Enumerable.Range(0, r.FieldCount).Any(i => r.GetName(i) == "RowVersion") && !r.IsDBNull(r.GetOrdinal("RowVersion"))
            ? (byte[])r.GetValue(r.GetOrdinal("RowVersion")) : null;
        // db 213: how many of the sheet's placements now hold a job title. No such column = a database before 213, which ignored the titles sent.
        int? jobTitles = Enumerable.Range(0, r.FieldCount).Any(i => r.GetName(i) == "JobTitles") ? r.GetInt32(r.GetOrdinal("JobTitles")) : null;
        return (r.GetInt32(0), version, jobTitles);
    }

    private static void AddMm(SqlCommand cmd, string name, double value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.Decimal);
        p.Precision = 9;
        p.Scale = 2;
        p.Value = ProjectSetPayload.Mm(value);
    }

    internal static void AddGovernanceParameters(SqlCommand cmd, string changedBy, string basis)
    {
        AddNVarChar(cmd, "@Basis", 1000, basis);
        AddNVarChar(cmd, "@ChangedBy", 150, changedBy);
    }

    private static void AddNVarChar(SqlCommand cmd, string name, int size, string value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.NVarChar, size);
        p.Value = string.IsNullOrWhiteSpace(value) ? DBNull.Value : value;
    }

    private static void AddNVarCharDistinguishingEmpty(SqlCommand cmd, string name, int size, string? value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.NVarChar, size);
        p.Value = value is null ? DBNull.Value : value;
    }
}

/// <summary>A set to create (ProjectSetId null) or update; Owner is 'job' or 'office' and never changes once created.</summary>
internal sealed record ProjectSetSave(int? ProjectSetId, string JobNumber, string Name, string? Instructions, string Owner);

/// <summary>One sheet to add (ProjectSheetId null) or replace whole. Sizes in mm; placements in the stored frame.</summary>
/// <param name="ExpectedRowVersion">F23 (db 208): for an existing sheet, the version it was loaded at; the procedure refuses the save
/// (52046) when the sheet was saved by someone else since. Not sent for a new sheet.</param>
internal sealed record ProjectSheetSave(int? ProjectSheetId, string SheetName, string? SheetNumber, double WidthMm, double HeightMm,
    IReadOnlyList<ProjectPlacementPayload> Placements, byte[]? ExpectedRowVersion = null);

/// <param name="RowVersion">F23: the saved sheet's new version, the one the next save of it must name.</param>
/// <param name="JobTitles">db 213: how many of the saved sheet's placements hold a job title, as the procedure counted them after the
/// save; null when the database did not say (before 213, where a title sent is not kept).</param>
internal sealed record ProjectSheetSaveResult(bool Ok, string Message, int? ProjectSetId, int? ProjectSheetId, byte[]? RowVersion = null, int? JobTitles = null);

/// <summary>
/// One drawing being made a standard: what the gatekeeper picked in the model, plus what they typed
/// about it. The view id and document name are the binding the number is minted against.
/// </summary>
internal sealed record NewDetailRequest(
    string Title,
    string? Discipline,
    string? Kind,
    bool IsSheet,
    string DocumentName,
    long ViewElementId,
    string ViewName,
    string ViewKind);
