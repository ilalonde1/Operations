#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// What the catalogue says versus what the model holds.
///
/// The census that built the catalogue ran once, in August, as a migration. Nothing has compared
/// the two since, so between 2026-08-06 and now the only way to learn that a view had been renamed,
/// deleted, or given a KOR-D number by hand was for somebody to notice. This is the comparison,
/// on demand.
///
/// It REPORTS. It changes nothing. Healing is done deliberately, through detail.RecordOccurrence
/// and detail.RemoveOccurrence, because every one of these findings has more than one right answer
/// and picking automatically would be a guess.
/// </summary>
internal static class DetailReconciler
{
    internal static async Task<ReconcileReport> CompareAsync(
        DetailIntake intake, KorStandardsReadRepository catalogue, TimeSpan bridgeTimeout)
    {
        // An EMPTY known-set on purpose: reconcile exists to check the catalogue, so it reads the
        // number on every view rather than trusting the catalogue's own record of which views
        // it holds. That is the slow path (~25s against the 1,079-view standards model) and it is
        // the right one here — the fast path is for the Add screen, which only needs the views
        // nobody has catalogued yet.
        var snapshot = await intake.ListDetailViewsAsync(new HashSet<long>(), bridgeTimeout, "Nothing was changed.");
        return Compare(snapshot, await catalogue.LoadCatalogueBindingAsync());
    }

    internal static ReconcileReport Compare(ModelViewSnapshot snapshot, IReadOnlyList<CatalogueBindingRow> rows)
    {

        var byViewId = snapshot.Views.ToDictionary(x => x.Id);
        var catalogued = new HashSet<long>(rows.Where(x => x.ViewElementId.HasValue).Select(x => x.ViewElementId!.Value));

        var unreachable = new List<string>();
        var renamed = new List<string>();
        var unbound = new List<string>();
        var otherDocument = new List<string>();
        var wrongNumber = new List<string>();
        var legends = new List<string>();

        foreach (var row in rows)
        {
            if (row.ViewElementId is not { } viewId)
            {
                // A detail with no occurrence at all is invisible to the palette and to publish —
                // it exists only in the register.
                unbound.Add($"{row.DetailNumber} — {row.Title}");
                continue;
            }

            // Every row is recorded under the MASTER's name (DetailIntake.RecordedDocumentName). One that is not
            // cannot be compared here and stops a publish once it sits on an office sheet: its own finding.
            if (!string.Equals(row.DocumentName, snapshot.RecordedAs, StringComparison.OrdinalIgnoreCase))
            {
                otherDocument.Add($"{row.DetailNumber} → {row.DocumentName}");
                continue;
            }

            if (!byViewId.TryGetValue(viewId, out var view))
            {
                unreachable.Add($"{row.DetailNumber} — {row.Title} (view {viewId} is not in the model)");
                continue;
            }

            // F16 (audit 18 Dec): the publish's own rule (MasterPublisher.ResolveDetailViews, the connector's BindingRefusal) - the name
            // must be EXACTLY the recorded one. A case-only change or a trailing space read "agree" here while the publish refused it.
            if (!string.Equals(view.Name, row.ViewName, StringComparison.Ordinal))
            {
                renamed.Add($"{row.DetailNumber}: catalogue says \"{row.ViewName}\", model says \"{view.Name}\"");
            }

            // F16: the number typed on the view (View Prefix) is another detail's: the publish reads the view as two details and refuses.
            if (IsDetailNumber(view.Prefix) && !string.Equals(view.Prefix.Trim(), row.DetailNumber.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                wrongNumber.Add($"{row.DetailNumber}: its view \"{view.Name}\" ({viewId}) carries {view.Prefix.Trim().ToUpperInvariant()}");
            }

            // F16: a legend is found, not missing - but KOR Details places drafting views only, so it is reported apart, never as a difference.
            if (string.Equals(view.Kind, "Legend", StringComparison.OrdinalIgnoreCase))
            {
                legends.Add($"{row.DetailNumber} — {row.Title} (legend \"{view.Name}\")");
            }
        }

        // A view stamped with a KOR-D the catalogue has never issued. Two ways this happens: a
        // number typed by hand, or a detail added and then removed from the catalogue.
        var uncatalogued = snapshot.Views
            .Where(x => x.IsCatalogued && !catalogued.Contains(x.Id))
            .Select(x => $"{x.Prefix.ToUpperInvariant()} on view \"{x.Name}\" ({x.Id})")
            .ToList();

        return new ReconcileReport(
            snapshot.FileRead,
            snapshot.Views.Count,
            rows.Count,
            unreachable,
            renamed,
            unbound,
            uncatalogued,
            otherDocument,
            wrongNumber,
            legends);
    }
}

/// <summary>
/// WHAT THIS COVERS: details whose view is missing from the open model, views renamed since the
/// catalogue last looked, details with no occurrence at all, views carrying a KOR-D the catalogue
/// never issued, and rows recorded against a different document. F16 (audit 18 Dec): a view whose name differs in any way from
/// the recorded one (case and spaces included, the publish's rule), a bound view carrying another detail's number, and - reported
/// apart, never counted as a difference - the details drawn as legends.
///
/// WHAT IT DOES NOT COVER: whether the drawing inside a view still shows what the title claims —
/// nothing here opens the geometry. It does not check the rendered art or the PDF against the view,
/// and it only sees the ONE model that is open, so a detail living in a file nobody has open is
/// reported as unreachable rather than examined.
///
/// A same-class fault it would NOT catch: two catalogue rows bound to the SAME view. The unique
/// index on (DocumentName, ViewElementId) makes that impossible today, so it is the database's job,
/// not this report's — but if that index were ever dropped, this report would stay silent.
/// </summary>
internal sealed record ReconcileReport(
    string DocumentName,
    int ViewsInModel,
    int CatalogueRows,
    IReadOnlyList<string> ViewMissingFromModel,
    IReadOnlyList<string> ViewRenamed,
    IReadOnlyList<string> DetailWithNoView,
    IReadOnlyList<string> NumberInModelButNotCatalogued,
    IReadOnlyList<string> RecordedAgainstAnotherDocument,
    IReadOnlyList<string>? ViewCarriesAnotherNumber = null,
    IReadOnlyList<string>? Legends = null)
{
    // F16: Legends are reported, never counted as a difference.
    internal int FindingCount =>
        ViewMissingFromModel.Count + ViewRenamed.Count + DetailWithNoView.Count + NumberInModelButNotCatalogued.Count
        + RecordedAgainstAnotherDocument.Count + (ViewCarriesAnotherNumber?.Count ?? 0);

    internal bool IsClean => FindingCount == 0;

    internal string Headline => IsClean
        ? $"Catalogue and model agree: {CatalogueRows} rows against {ViewsInModel} views in {DocumentName}."
        : $"{FindingCount} difference(s) between the catalogue and {DocumentName}.";

    internal string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine(Headline);
        text.AppendLine();
        text.AppendLine($"Model:     {ViewsInModel} drafting views and legends in {DocumentName}");
        text.AppendLine($"Catalogue: {CatalogueRows} live detail rows");
        text.AppendLine();

        Section(text, "Detail whose view is not in this model", ViewMissingFromModel);
        Section(text, "View renamed since the catalogue last looked", ViewRenamed);
        Section(text, "Detail with no view recorded at all", DetailWithNoView);
        Section(text, "View carrying a number the catalogue never issued", NumberInModelButNotCatalogued);

        Section(text, "Detail recorded under another file's name, which stops a publish once it is on a standard sheet", RecordedAgainstAnotherDocument);
        Section(text, "View carrying another detail's number, which stops a publish", ViewCarriesAnotherNumber ?? Array.Empty<string>());
        Section(text, "Legend: found in the model and not a difference, but drafters cannot place a legend from KOR Details (it is used on sheets)",
            Legends ?? Array.Empty<string>());

        if (IsClean)
        {
            text.AppendLine("Nothing to fix.");
        }
        else
        {
            text.AppendLine("Nothing has been changed. If a drawing was renamed, rename it back in the authoring file,");
            text.AppendLine("save and close the file, then run Reconcile again.");
        }

        return text.ToString();
    }

    private static void Section(StringBuilder text, string heading, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        text.AppendLine($"{heading} ({items.Count}):");
        // Ten is enough to see the shape; the count above is the population, so the reader is never
        // left inferring a total from a sample.
        foreach (var item in items.Take(10))
        {
            text.AppendLine($"  - {item}");
        }

        if (items.Count > 10)
        {
            text.AppendLine($"  ... and {items.Count - 10} more of {items.Count}.");
        }

        text.AppendLine();
    }
}
