#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static Kor.Operations.StandardDetails.BridgeJson;

namespace Kor.Operations.StandardDetails;

/// <summary>One drafting view or legend in the authoring file, and the KOR-D number it carries (if any).</summary>
/// <param name="KnownToCatalogue">
/// True when the catalogue already holds an occurrence for this view id. When it does, the number typed on the view is
/// not read at all and <see cref="Prefix"/> stays empty - see <see cref="DetailIntake.ListDetailViewsAsync"/> for why.
/// </param>
internal sealed record ViewInModel(long Id, string Name, string Kind, string Prefix, bool KnownToCatalogue)
{
    /// <summary>
    /// True when this drawing is already a standard — either the catalogue knows the view, or the
    /// view itself carries a KOR-D number somebody typed in without telling the catalogue.
    /// </summary>
    internal bool IsCatalogued => KnownToCatalogue || IsDetailNumber(Prefix);
}

/// <summary>What the authoring file holds.</summary>
/// <param name="FileRead">The file the views were read from: what a person is told.</param>
/// <param name="RecordedAs">The document name the catalogue records those views under: what rows are compared with.</param>
internal sealed record ModelViewSnapshot(
    string FileRead,
    string RecordedAs,
    IReadOnlyList<ViewInModel> Views)
{
    internal IReadOnlyList<ViewInModel> Uncatalogued => Views.Where(x => !x.IsCatalogued).ToList();
}

/// <summary>
/// The model half of adding a detail: find the drawings that are not yet standards, and check the one the gatekeeper picked
/// again, in the current authoring file, right before its number is used.
///
/// The catalogue half is detail.AddDetail via KorStandardsPromoterRepository. A number is bound to a drawing by its view id and
/// name; nothing is written into the Revit file (publish, the composer and the drafters' palette all find a drawing that way).
/// </summary>
internal sealed class DetailIntake
{
    internal const string NoNumberUsed = "No number was used.";

    // Matches MasterPublisher: the bridge reads parameters in batches, and 300 ids per call is the
    // size already proven against the 1,079-view standards model.
    private const int ParameterBatchSize = 300;

    private readonly StandardDetailsMasterPublishOptions _options;
    private readonly AuthoringFile _file;

    internal DetailIntake(DrafterBridgeClient bridge, StandardDetailsMasterPublishOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _file = new AuthoringFile(bridge, options);
    }

    /// <summary>
    /// The document name an occurrence is recorded against: the MASTER's, although the drawing is READ from the authoring file.
    /// Publish saves the authoring file as the MASTER, so the view ids are the same in both; and everything that uses a recorded
    /// detail uses it from the MASTER. The connector refuses the whole publish when a detail on an office sheet is recorded under
    /// any other name (BridgeExec.CataloguePublish OfficeLayout), and so do the cover sheets (CoverProjectSet ProjectSet.Parse).
    /// Taken from the configured path, never from a title Revit reports: it is half of the occurrence's unique key.
    /// </summary>
    internal string RecordedDocumentName => Path.GetFileName(_options.MasterPath);

    /// <summary>The name of the file the drawings are read from, for the screen.</summary>
    internal string FileRead => Path.GetFileName(_options.AuthoringPath);

    /// <summary>
    /// Every drafting view and legend in the authoring file. Views that are not already standards are
    /// the candidates for "make this a standard detail".
    ///
    /// WHY <paramref name="knownViewIds"/> EXISTS. getparams returns EVERY parameter on an element
    /// — 46 of them on a drafting view — and there is no way to ask for one by name. Reading the
    /// number on all 1,079 views in the standards model measured 25.1 seconds against the live
    /// bridge on 2026-09-28, in four batches of 300. But the catalogue already knows which view ids it
    /// holds, and that read is milliseconds, so it is only read for views the catalogue has never heard of.
    ///
    /// Pass an empty set to force the slow, complete read (what reconcile wants when it is checking
    /// the catalogue rather than trusting it).
    /// </summary>
    internal Task<ModelViewSnapshot> ListDetailViewsAsync(IReadOnlySet<long> knownViewIds, TimeSpan bridgeTimeout, string nothing = NoNumberUsed)
        => _file.WithCurrentAsync(nothing, async reads =>
        {
            var candidates = await CandidatesAsync(reads);
            if (candidates.Count == 0)
            {
                throw reads.Stop("The authoring file holds no drafting views or legends.");
            }

            var numbers = await ReadNumbersAsync(candidates.Where(x => !knownViewIds.Contains(x.Id)).Select(x => x.Id).ToList(), reads);
            var views = candidates
                .Select(x => new ViewInModel(x.Id, x.Name, x.Kind, numbers.TryGetValue(x.Id, out var n) ? n : "", knownViewIds.Contains(x.Id)))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new ModelViewSnapshot(FileRead, RecordedDocumentName, views);
        }, bridgeTimeout);

    /// <summary>
    /// Checks <paramref name="picked"/> again in the CURRENT authoring file and only then runs <paramref name="mint"/>, the one call
    /// that uses a number, with the publish lock still held. Any stop before it is an <see cref="AuthoringFileException"/>.
    /// </summary>
    internal Task<T> AddCheckedAsync<T>(ViewInModel picked, Func<Task<IReadOnlySet<long>>> knownViewIds, Func<Task<T>> mint, TimeSpan bridgeTimeout)
        => _file.WithCurrentAsync(NoNumberUsed, async reads =>
        {
            var now = (await CandidatesAsync(reads)).FirstOrDefault(x => x.Id == picked.Id)
                ?? throw reads.Stop("That drawing is no longer in the authoring file. Press Reload and pick it again.");
            if (!string.Equals(now.Name, picked.Name, StringComparison.Ordinal))
            {
                throw reads.Stop("That drawing has been renamed since the list was loaded. Press Reload and pick it again.");
            }

            // The catalogue trims the name it records and publish compares it exactly: such a detail could never be published.
            if (now.Name.Length == 0 || now.Name != now.Name.Trim())
            {
                throw reads.Stop("That drawing's name starts or ends with a space. Rename it in the authoring file, save and close the file, then press Reload.");
            }

            if ((await ReadNumbersAsync([now.Id], reads)).TryGetValue(now.Id, out var number) && IsDetailNumber(number))
            {
                throw reads.Stop("That drawing already carries a standard detail number in Revit.");
            }

            IReadOnlySet<long> known;
            try
            {
                known = await knownViewIds();
            }
            catch (Exception ex)
            {
                throw reads.Stop("The catalogue could not be read. Check that you are on the office network, then try again.", ex);
            }

            if (known.Contains(now.Id))
            {
                throw reads.Stop("That drawing is already in the catalogue. Press Reload.");
            }

            return await mint();
        }, bridgeTimeout);

    /// <summary>detail.DetailOccurrence admits only these two kinds (CK_Occ_ViewKind), the only ones a standard detail is drawn in.</summary>
    private static async Task<IReadOnlyList<AuthoringView>> CandidatesAsync(AuthoringFile.Reads reads)
        => (await reads.ViewsAsync())
            .Where(x => string.Equals(x.Kind, "DraftingView", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(x.Kind, "Legend", StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>The KOR-D number somebody typed on each view ("View Prefix"), where there is one.</summary>
    private static async Task<IReadOnlyDictionary<long, string>> ReadNumbersAsync(IReadOnlyList<long> viewIds, AuthoringFile.Reads reads)
    {
        var numbers = new Dictionary<long, string>();
        foreach (var batch in viewIds.Chunk(ParameterBatchSize))
        {
            var reply = await reads.SendAsync(new { verb = "getparams", docPath = reads.DocPath, ids = batch }, "read the drawings");
            var answered = new HashSet<long>();
            foreach (var item in EnumerateResultItems(reply.Result, "elements", "items", "results"))
            {
                if (!TryGetInt64(item, "id", out var id))
                {
                    continue;
                }

                // A view with no number is a legitimate candidate, not an error.
                answered.Add(id);
                if (TryReadViewPrefix(item, out var number))
                {
                    numbers[id] = number;
                }
            }

            // A view left out of the reply is not a view without a number (the rule publish has).
            if (batch.Any(x => !answered.Contains(x)))
            {
                throw reads.Stop("Revit did not read every drawing. Press Reload to try again.");
            }
        }

        return numbers;
    }
}
