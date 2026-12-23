using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The Standard Details window's fixes from the 8 Dec walk: the list filters as you type; Approve is off for what is already
/// approved; the line under a drawing is a date, not the capture's machine text; and a long Tools action shows a busy band
/// and turns the Tools menu off.
///
/// Covers: the debounce (many keystrokes, one search with the last text; a query already loaded is not searched again; Enter
/// searches at once), the Approve rule, the caption format, and the busy band's state on a built window (rendered to
/// standard-details-busy.png; Publish and Save layout are never run). Does not cover: the database search itself, the band
/// during a real Publish or Save layout (they write the MASTER and the office sets), or column widths (looked at in the
/// app's render). A same-class fault it would NOT catch: a long action other than Publish and Save layout
/// that does not call ShowLongRunning.
/// </summary>
[Collection("One WPF Application per test process")]
public sealed class StandardDetailsWindowUiTests
{
    [Fact]
    public void Typing_searches_once_after_the_pause_with_the_last_text()
    {
        var searched = RunOnDispatcher(async dispatcher =>
        {
            var text = "";
            var runs = new List<string>();
            var search = new SearchAsYouType(TimeSpan.FromMilliseconds(80), () => text, () => { runs.Add(text); return Task.CompletedTask; }, dispatcher);
            search.Loaded("");
            foreach (var typed in new[] { "s", "st", "ste", "stee", "steel" })
            {
                text = typed;
                search.TextChanged();
                await Task.Delay(20);
            }

            await Task.Delay(400);
            search.Loaded(text); // the search loaded the list with it

            // A box set by code to what the list already holds (a jump clears it, then loads): no second search.
            search.TextChanged();
            await Task.Delay(400);

            // Enter: at once, even with nothing changed.
            await search.NowAsync();
            return runs;
        });

        Assert.Equal(new[] { "steel", "steel" }, searched);
    }

    [Theory]
    //          mayDecide promoter detailOrPart status      submitted  enabled
    [InlineData(true,     true,    true,        "Pending",  false,     true)]
    [InlineData(true,     true,    true,        "Held",     false,     true)]
    [InlineData(true,     true,    true,        "Rejected", false,     true)]
    [InlineData(true,     true,    true,        "Approved", false,     false)] // the 8 Dec walk: it stayed enabled
    [InlineData(false,    true,    true,        "Pending",  false,     false)]
    [InlineData(true,     false,   true,        "Pending",  false,     false)]
    [InlineData(true,     true,    false,       null,       true,      true)]
    [InlineData(true,     true,    false,       null,       false,     false)]
    public void Approve_is_for_what_is_not_yet_approved(bool mayDecide, bool hasPromoter, bool isDetailOrPart, string? status, bool submitted, bool enabled)
        => Assert.Equal(enabled, StandardDetailsWindow.CanApprove(mayDecide, hasPromoter, isDetailOrPart, status, submitted));

    [Fact]
    public void The_line_under_a_drawing_is_the_capture_date()
    {
        var pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        // 2026-10-30T21:59:38 UTC is the afternoon of 30 Oct in Vancouver; 05:00 UTC on 31 Oct is still the 30th there.
        Assert.Equal("captured 30 Oct 2026", StandardDetailsWindow.CaptureCaption(new DateTime(2026, 10, 30, 21, 59, 38, DateTimeKind.Utc), pacific));
        Assert.Equal("captured 30 Oct 2026", StandardDetailsWindow.CaptureCaption(new DateTime(2026, 10, 31, 5, 0, 0, DateTimeKind.Utc), pacific));
        Assert.Equal("No captured drawing.", StandardDetailsWindow.CaptureCaption(null, pacific));
    }

    /// <summary>Jim, 16 Dec: when a detail was drawn says more to an engineer than "pending". Who may decide still sees the status;
    /// a part keeps it, having no date. Does not cover the window itself (StandardDetailsEngineerWalkTests).</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void The_status_is_for_those_who_decide_it(bool mayDecide, bool isPart, bool sees)
        => Assert.Equal(sees, StandardDetailsWindow.SeesStatus(mayDecide, isPart));

    [Theory]
    [InlineData(false, false, false, "Pending", "Not ready yet")]
    [InlineData(false, false, false, "Held", "Not ready yet")]
    [InlineData(false, false, false, "Approved", "")] // it may still wait for a publish, so nothing is promised
    [InlineData(false, false, false, "Rejected", "Rejected: not a standard")] // F07: an engineer is warned
    [InlineData(false, false, true, "Rejected", "Rejected: not a standard")]  // F07: a rejected sheet too
    [InlineData(true, false, true, "Rejected", "")]                           // the decider sees the status itself
    [InlineData(false, false, true, "Pending", "")]
    [InlineData(false, true, false, "Pending", "")]
    [InlineData(true, false, false, "Pending", "")]
    [InlineData(true, false, false, "Held", "")]
    public void An_engineer_is_told_which_details_are_not_ready(bool mayDecide, bool isPart, bool isSheet, string status, string says)
        => Assert.Equal(says, StandardDetailsWindow.NotReady(mayDecide, isPart, isSheet, status));

    /// <summary>16 Dec call: Griffin could not approve and nothing said why; the words promised drafters more than Approve gives.</summary>
    [Theory]
    //          approve enabled mayDecide promoter status      part   says
    [InlineData(true,  true,  true,  true,  "Pending",  false, "after the next Publish to Master")]
    [InlineData(true,  true,  true,  true,  "Pending",  true,  "Quick Insert")]
    [InlineData(false, true,  true,  true,  "Approved", false, "never place it")]
    [InlineData(true,  false, false, true,  "Pending",  false, "Only a gatekeeper")]
    [InlineData(false, false, false, false, null,       false, "Only a gatekeeper")]
    [InlineData(true,  false, true,  true,  "Approved", false, "already approved")]
    [InlineData(true,  false, true,  true,  null,       false, "Choose something")]
    [InlineData(false, false, true,  false, "Pending",  false, "only reads")]
    public void Approve_and_Reject_say_what_they_do_or_why_they_are_grey(bool approve, bool enabled, bool mayDecide, bool promoter, string? status, bool part, string says)
        => Assert.Contains(says, StandardDetailsWindow.DecideTip(approve, enabled, mayDecide, promoter, status, part, isSheet: false));

    [Fact]
    public void A_sheet_is_never_promised_to_drafters_as_a_detail_to_place()
    {
        foreach (var approve in new[] { true, false })
            Assert.DoesNotContain("drafters", StandardDetailsWindow.DecideTip(approve, true, true, true, "Pending", isPart: false, isSheet: true));
    }

    [Fact]
    public void The_words_fit_who_reads_them()
    {
        Assert.DoesNotContain("pprov", StandardDetailsWindow.Purpose(mayDecide: false));
        Assert.DoesNotContain("pprov", StandardDetailsWindow.DetailHint(mayDecide: false));
        Assert.Contains("after the next Publish to Master", StandardDetailsWindow.DetailHint(mayDecide: true));
    }

    [Theory]
    [InlineData(125, "General", "", "There are no General sheets. 125 General details are on the Details tab.", "Show the 125 details")]
    [InlineData(1, "Steel", "hss", "There are no Steel sheets matching \"hss\". 1 Steel detail is on the Details tab.", "Show the 1 detail")]
    [InlineData(44, null, "steel", "There are no sheets matching \"steel\". 44 details are on the Details tab.", "Show the 44 details")]
    [InlineData(0, null, "zzz", "There are no sheets matching \"zzz\". No details match either.", "")]
    public void An_empty_sheet_list_says_where_the_details_are(int details, string? discipline, string search, string text, string button)
        => Assert.Equal((text, button), StandardDetailsWindow.EmptySheets(details, discipline, search, ofOneType: false));

    [Fact]
    public void An_empty_sheet_list_names_the_type_filter()
        => Assert.StartsWith("There are no Concrete sheets of the chosen type.", StandardDetailsWindow.EmptySheets(3, "Concrete", "", ofOneType: true).Text);

    // Row 10370 (Ian 19 Dec): the gatekeeper's tasks under their own button, seen only by the gatekeeper; Update Bluebeam tool sets and
    // Sync Part Images cut. These cover the role helper (StandardDetailsMenu) and the lines each role sees in the Tools and Gatekeeper
    // menus of a BUILT window (the xaml, set through ShowMenusFor). They do not cover the rights themselves (StandardDetailsAccessPolicy
    // reads the security groups; the engineer walk sets them live) or what each handler does. A same-class fault they would NOT catch:
    // a line shown to the right role whose Click is wired to the wrong handler.
    // Ian 22 Dec (Griffin 4): Registers and catalogue history is the gatekeeper's; Tools keeps the one part of it that is everyone's, My proposals.
    private static readonly string[] EveryonesTools = { "Compose Sheet", "-", "Add KOR details to my Bluebeam", "-", "Propose a detail", "My proposals" };
    private static readonly string[] ApproverGatekeeper = { "Proposals", "-", "Edit title / discipline", "Retire detail", "-", "Reconcile with the model", "-", "Registers and catalogue history" };
    private static readonly string[] PublisherGatekeeper = { "Proposals", "-", "Edit title / discipline", "Retire detail", "-", "Reconcile with the model", "-", "Registers and catalogue history", "-", "Publish to Master", "Save layout from Master" };

    [Fact]
    public void A_contributor_sees_tools_and_no_gatekeeper_button()
    {
        Assert.Equal(EveryonesTools, StandardDetailsMenu.Tools);
        Assert.False(StandardDetailsMenu.ShowsGatekeeper(mayApprove: false, mayPublish: false));
        Assert.Empty(StandardDetailsMenu.Gatekeeper(mayApprove: false, mayPublish: false));
        Assert.Equal((false, false), StandardDetailsMenu.Rights(null));
        Assert.Equal((false, false), StandardDetailsMenu.Rights(new StandardDetailsAccessPolicy("nobody-10370@example.invalid")));
    }

    [Fact]
    public void An_approver_sees_the_gatekeeper_button_without_its_publisher_section()
    {
        Assert.True(StandardDetailsMenu.ShowsGatekeeper(mayApprove: true, mayPublish: false));
        Assert.False(StandardDetailsMenu.ShowsPublisherSection(mayPublish: false));
        Assert.Equal(ApproverGatekeeper, StandardDetailsMenu.Gatekeeper(mayApprove: true, mayPublish: false));
    }

    [Fact]
    public void A_publisher_sees_all_of_the_gatekeeper_menu()
    {
        Assert.True(StandardDetailsMenu.ShowsGatekeeper(mayApprove: true, mayPublish: true));
        Assert.Equal(PublisherGatekeeper, StandardDetailsMenu.Gatekeeper(mayApprove: true, mayPublish: true));
    }

    [Fact]
    public void The_built_window_shows_each_role_what_the_helper_says_and_loses_no_line()
    {
        var seen = new Dictionary<string, (bool Button, string[] Tools, string[] Gatekeeper, string[] AllLines)>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var window = new StandardDetailsWindow(); // built, never shown: Loaded (the database) never runs
                foreach (var (who, approve, publish) in new[] { ("contributor", false, false), ("approver", true, false), ("publisher", true, true) })
                {
                    window.ShowMenusFor(approve, publish);
                    seen[who] = (window.GatekeeperButton.Visibility == Visibility.Visible, MenuLines(window.ToolsButton, visibleOnly: true),
                        MenuLines(window.GatekeeperButton, visibleOnly: true),
                        MenuLines(window.ToolsButton, visibleOnly: false).Concat(MenuLines(window.GatekeeperButton, visibleOnly: false)).ToArray());
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The window was not built within a minute.");
        Assert.True(failure is null, $"The window failed: {failure}");

        Assert.Equal((false, true, true), (seen["contributor"].Button, seen["approver"].Button, seen["publisher"].Button));
        foreach (var who in seen.Keys) Assert.Equal(StandardDetailsMenu.Tools, seen[who].Tools);
        Assert.Equal(StandardDetailsMenu.Gatekeeper(true, false), seen["approver"].Gatekeeper);
        Assert.Equal(StandardDetailsMenu.Gatekeeper(true, true), seen["publisher"].Gatekeeper);

        // No line a role had is lost: the 8 kept of the old Tools menu's 11 (Update Bluebeam tool sets and Sync Part Images cut; Refresh cut by
        // row 10472 W2 item 4: the list reads itself again when the catalogue moves).
        var kept = new[] { "Edit title / discipline", "Retire detail", "Reconcile with the model", "Compose Sheet", "Publish to Master", "Save layout from Master",
            "Add KOR details to my Bluebeam", "Registers and catalogue history" };
        Assert.DoesNotContain("Refresh", seen["publisher"].AllLines);
        Assert.Empty(kept.Except(seen["publisher"].Tools.Concat(seen["publisher"].Gatekeeper)));
        // The registers are in the Gatekeeper menu and nowhere in Tools; someone with no Gatekeeper button (asserted above) has no line that opens them.
        Assert.DoesNotContain("Registers and catalogue history", seen["contributor"].Tools);
        Assert.Contains("Registers and catalogue history", seen["approver"].Gatekeeper);
        Assert.Contains("My proposals", seen["contributor"].Tools);
        Assert.DoesNotContain("Update Bluebeam tool sets", seen["publisher"].AllLines);
        Assert.DoesNotContain("Sync Part Images", seen["publisher"].AllLines);
    }

    // Row 10369 (Ian #157049, #157063): Propose a detail / Suggest a change (EditDetailWindow.ForProposal), the gatekeeper's Proposals
    // list (the Registers' Proposals tab), Accept and Decline, the outcome the proposer reads, the count on the Gatekeeper button, and
    // the app before db 211 is installed. The database half (propose, refuse without a reason, record who and when, the reader sees the
    // outcome) is proven by db 211's own probes on live KorStandards (12, or 11 when no retired detail exists to probe with). Not covered here: a proposal sent and decided end to end from
    // the app (that writes live rows; it is the on-screen check once 211 is applied), and what Add detail does (its own tests).
    // A same-class fault these would NOT catch: the Proposals tab listing another person's proposals under "My proposals".

    [Fact]
    public void A_new_proposal_needs_a_title_its_drawing_attached_and_why_a_change_only_what_should_change()
    {
        // Ian #157077: a new detail attaches its drawing (no typed location); a change asks one thing.
        Assert.Equal("A title is required.", EditDetailWindow.ProposalRefusal(false, " ", true, "Redrawn five times"));
        Assert.StartsWith("Attach the drawing", EditDetailWindow.ProposalRefusal(false, "Sill angle", false, "Redrawn five times"));
        Assert.StartsWith("Say why", EditDetailWindow.ProposalRefusal(false, "Sill angle", true, "  "));
        Assert.Null(EditDetailWindow.ProposalRefusal(false, "Sill angle", true, "Redrawn five times"));
        Assert.Equal("Say what should change.", EditDetailWindow.ProposalRefusal(true, "", false, " "));
        Assert.Null(EditDetailWindow.ProposalRefusal(true, "", false, "The hook bar is missing at the end"));
        Assert.Equal("KOR-D-01008 (the catalogue detail)", EditDetailWindow.CatalogueDetailLocation("KOR-D-01008"));
    }

    [Fact]
    public void A_proposal_file_is_kept_on_the_share_under_a_name_that_never_repeats()
    {
        Assert.True(StandardDetailsFileStore.IsSharedPath(@"\\Kor-fs01\Drafting\KOR-Standards\proposals\a.png"));
        foreach (var local in new[] { @"C:\Users\jd\Desktop\a.png", @"\\?\C:\a.png", @"D:\a.pdf", "", null })
            Assert.False(StandardDetailsFileStore.IsSharedPath(local));

        Assert.Equal(@"\\Kor-fs01\Drafting\KOR-Standards\proposals", new StandardDetailsFileStore(@"\\Kor-fs01\Drafting").ProposalFolder);
        var at = new DateTime(2026, 12, 20, 15, 30, 0, DateTimeKind.Utc);
        var names = Enumerable.Range(0, 1000).Select(_ => StandardDetailsFileStore.ProposalFileName("jd@korstructural.com", ".PNG", at, Guid.NewGuid())).ToList();
        Assert.Equal(1000, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, n => Assert.Matches(@"^20261220-153000-jd-[0-9a-f]{32}\.png$", n));
        Assert.Equal("20261220-153000-J_Doe-00000000000000000000000000000001.pdf",
            StandardDetailsFileStore.ProposalFileName("J Doe", ".pdf", at, new Guid("00000000-0000-0000-0000-000000000001")));
    }

    /// <summary>Review 5792 (b): when a failed proposal's copied drawing cannot be deleted (here: held open by another handle), DeleteFiles
    /// logs it and returns, so ProposeAsync's catch rethrows the ORIGINAL failure. Covers DeleteFiles on a locked file. Does not cover
    /// ProposeAsync itself (it needs the database): the catch below is a copy of ProposeAsync's, so it would NOT catch that real catch
    /// drifting from the copy, nor a new statement added to it that throws.</summary>
    [Fact]
    public void A_failed_cleanup_is_logged_and_never_hides_the_original()
    {
        var locked = Path.Combine(Path.GetTempPath(), "kor-proposal-locked-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(locked, new byte[] { 1, 2, 3 });
        try
        {
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var original = new InvalidOperationException("the server call failed");
                Action propose = () =>
                {
                    try { throw original; }
                    catch { new StandardDetailsFileStore(Path.GetTempPath()).DeleteFiles(new[] { locked }); throw; }
                };
                var thrown = Assert.Throws<InvalidOperationException>(propose);
                Assert.Same(original, thrown);
                Assert.True(File.Exists(locked), "The locked file was not expected to be deleted.");
            }
        }
        finally
        {
            File.Delete(locked);
        }
    }

    /// <summary>Review 5792 (a): another program holding the clipboard makes WPF's Clipboard throw a COMException; the proposal form
    /// catches it, says so under the attachment, and nothing escapes the Ctrl+V handler. Covers ReadClipboard, the one path every
    /// clipboard read in the form goes through. Does not cover a real locked clipboard (not reproducible in a test).
    /// A same-class fault it would NOT catch: a new Clipboard call in the form written outside ReadClipboard.</summary>
    [Fact]
    public void A_locked_clipboard_is_said_in_the_form_and_nothing_throws()
    {
        string seen = "";
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var propose = EditDetailWindow.ForProposal(null, "", "");
                var busy = propose.ReadClipboard(() => throw new System.Runtime.InteropServices.COMException("OpenClipboard failed", unchecked((int)0x800401D0)));
                seen = $"{busy}|{propose.AttachedText.Text}|{propose.HasAttachment}";
                var read = propose.ReadClipboard(() => { });
                seen += $"|{read}|{propose.AttachedText.Text}";
                // Review 5827: with a drawing attached, a busy clipboard keeps the attachment said; the next good read clears the busy line.
                propose.Attach(null, new byte[] { 1, 2, 3 });
                propose.ReadClipboard(() => throw new System.Runtime.InteropServices.COMException("OpenClipboard failed", unchecked((int)0x800401D0)));
                seen += $"|{propose.AttachedText.Text}|{propose.HasAttachment}";
                propose.ReadClipboard(() => { });
                seen += $"|{propose.AttachedText.Text}";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The form was not built within a minute.");
        Assert.True(failure is null, $"The clipboard failure escaped: {failure}");
        var attached = EditDetailWindow.AttachedDescription(null, new byte[] { 1, 2, 3 });
        Assert.Equal($"False|{EditDetailWindow.ClipboardBusyText}|False|True|{EditDetailWindow.AttachedDescription(null, null)}"
            + $"|{attached}{Environment.NewLine}{EditDetailWindow.ClipboardBusyText}|True|{attached}", seen);
    }

    [Fact]
    public async Task A_proposal_file_is_never_stored_on_this_PC()
    {
        // A store whose root is a C:\ folder refuses, and writes nothing: DrawingAt never holds a path only this PC can open.
        var root = Path.Combine(Path.GetTempPath(), "kor-proposal-root-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(Path.GetTempPath(), "kor-proposal-src-" + Guid.NewGuid().ToString("N") + ".png");
        await File.WriteAllBytesAsync(source, new byte[] { 1, 2, 3 });
        try
        {
            var store = new StandardDetailsFileStore(root);
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => store.PrepareProposalFileAsync(source, null, "jd"));
            Assert.Contains("not one", refused.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.PrepareProposalFileAsync(null, new byte[] { 1 }, "jd"));
            Assert.False(Directory.Exists(root));
            // A shared root still refuses a file of another kind, before anything is written.
            var shared = new StandardDetailsFileStore(@"\\example.invalid\share");
            var txt = Path.ChangeExtension(source, ".txt");
            await File.WriteAllBytesAsync(txt, new byte[] { 1 });
            try { Assert.Contains("PDF, DWG, PNG or JPG", (await Assert.ThrowsAsync<InvalidOperationException>(() => shared.PrepareProposalFileAsync(txt, null, "jd"))).Message); }
            finally { File.Delete(txt); }
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public void Accept_names_the_attached_drawing_and_Add_detail_opens_filled_in()
    {
        var at = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(-7));
        var attached = new ProposalRow(3, "new", "", "zz Sill angle", "Steel", @"\\Kor-fs01\Drafting\KOR-Standards\proposals\20261220-170000-jd-ab.png",
            "Redrawn five times", "jd@korstructural.com", at, "open", "", null, "", "");
        Assert.StartsWith("the proposer attached it: 20261220-170000-jd-ab.png", RegistersWindow.AttachedDrawingWords(attached));
        Assert.Equal("it is at: 31097 central, view SK-12", RegistersWindow.AttachedDrawingWords(attached with { DrawingAt = "31097 central, view SK-12" }));

        string seen = "";
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var options = new StandardDetailsMasterPublishOptions(@"\\example\AUTHORING\a.rvt", @"\\example\MASTER\m.rvt", @"\\example\bridge");
                var add = new AddDetailWindow(new KorStandardsPromoterRepository("Server=none;Database=none"), new KorStandardsReadRepository("Server=none;Database=none"),
                    new DetailIntake(new DrafterBridgeClient(options.BridgeRoot), options), "gk@korstructural.com"); // built, never shown
                add.FillFrom(attached);
                seen = $"{add.TitleBox.Text}|{(add.DisciplineCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag}|{add.BasisBox.Text}|{add.ProposalDrawingLink.Visibility}";
                var plain = new AddDetailWindow(new KorStandardsPromoterRepository("Server=none;Database=none"), new KorStandardsReadRepository("Server=none;Database=none"),
                    new DetailIntake(new DrafterBridgeClient(options.BridgeRoot), options), "gk@korstructural.com");
                seen += $"|{plain.TitleBox.Text}|{plain.ProposalDrawingLink.Visibility}";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The window was not built within a minute.");
        Assert.True(failure is null, $"The window failed: {failure}");
        Assert.Equal("zz Sill angle|Steel|Proposed by jd@korstructural.com: Redrawn five times|Visible||Collapsed", seen);
    }

    [Fact]
    public void The_proposer_reads_the_outcome_in_words()
    {
        var at = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(-7));
        var open = new ProposalRow(1, "new", "", "Sill angle", "Steel", "C:\\snips\\a.pdf", "Redrawn five times", "jd@korstructural.com", at, "open", "", null, "", "");
        Assert.Equal("Open - waiting for the gatekeeper", RegistersWindow.OutcomeText(open));
        Assert.Equal("New detail", RegistersWindow.KindText(open));
        Assert.Equal("Accepted by gk 2026-12-20 - added as KOR-D-01400",
            RegistersWindow.OutcomeText(open with { Status = "accepted", DecidedBy = "gk", DecidedAtUtc = at, ResultDetailNumber = "KOR-D-01400" }));
        var change = open with { Kind = "change", DetailNumber = "KOR-D-01001" };
        Assert.Equal("Change KOR-D-01001", RegistersWindow.KindText(change));
        Assert.Equal("Accepted by gk 2026-12-20", RegistersWindow.OutcomeText(change with { Status = "accepted", DecidedBy = "gk", DecidedAtUtc = at }));
        Assert.Equal("Declined by gk 2026-12-20: Already a typical", RegistersWindow.OutcomeText(change with { Status = "declined", DecidedBy = "gk", DecidedAtUtc = at, DecidedBecause = "Already a typical" }));
        Assert.Equal("1 proposal to decide", RegistersWindow.ProposalsSummaryText("open", new[] { open }));
        Assert.Equal("2 of yours · 1 open", RegistersWindow.ProposalsSummaryText("mine", new[] { open, change with { Status = "declined" } }));
        Assert.Contains("Decline needs a reason", RegistersWindow.ProposalsHint(canDecide: true));
        Assert.Contains("your own proposals", RegistersWindow.ProposalsHint(canDecide: false));
        Assert.Equal(10, RegistersWindow.MinDeclineReason);
        Assert.Contains("declined", RejectReason.DeclineQuestion("\"Sill angle\""));
    }

    [Fact]
    public void A_proposal_call_says_what_happened_in_words_also_before_db_211()
    {
        Assert.Equal((true, "Proposal sent to the gatekeeper."), KorStandardsPromoterRepository.InWords("Proposal sent to the gatekeeper.", (true, "change")));
        Assert.Equal((false, KorStandardsPromoterRepository.ProposalsNotInstalled),
            KorStandardsPromoterRepository.InWords("x", (false, "Could not find stored procedure 'detail.ProposeDetail'.")));
        Assert.Equal((false, "DecideProposal: a decline needs a reason of at least 10 characters."),
            KorStandardsPromoterRepository.InWords("x", (false, "DecideProposal: a decline needs a reason of at least 10 characters.")));
        Assert.Equal("Gatekeeper  \u25BE", StandardDetailsWindow.GatekeeperLabel(null));
        Assert.Equal("Gatekeeper  \u25BE", StandardDetailsWindow.GatekeeperLabel(0));
        Assert.Equal("Gatekeeper (3)  \u25BE", StandardDetailsWindow.GatekeeperLabel(3));
    }

    [Fact]
    public void The_proposal_form_and_the_proposals_tab_are_built_for_each_role()
    {
        string seen = "";
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var edit = new EditDetailWindow("KOR-D-01001", "Sill angle", "Steel");
                var propose = EditDetailWindow.ForProposal(null, "", "");
                var suggest = EditDetailWindow.ForProposal("KOR-D-01001", "Sill angle", "Steel");
                seen = $"{edit.AttachPanel.Visibility}|{edit.DetailPanel.Visibility}|{edit.SaveButton.Content}|{edit.IsProposal}"
                    + $"|{propose.AttachPanel.Visibility}|{propose.TitlePanel.Visibility}|{propose.DetailPanel.Visibility}|{propose.AttachLabel.Text}|{propose.SaveButton.Content}|{propose.Title}|{propose.IsProposal}"
                    + $"|{suggest.Title}|{suggest.WindowTitleText.Text}|{suggest.TitlePanel.Visibility}|{suggest.DetailPanel.Visibility}|{suggest.DetailNumberText.Text}|{suggest.DetailTitleText.Text}|{suggest.WhyLabel.Text}|{suggest.AttachLabel.Text}";

                var window = new StandardDetailsWindow(); // built, never shown: Loaded (the database) never runs
                window.ShowProposalCount(2);
                seen += $"|{window.GatekeeperButtonText.Text}|{window.ProposalsMenuItem.InputGestureText}";
                window.ShowProposalCount(null);
                seen += $"|{window.GatekeeperButtonText.Text}|{window.ProposalsMenuItem.InputGestureText}";

                var reader = new KorStandardsReadRepository("Server=none;Database=none");
                foreach (var gatekeeper in new[] { true, false })
                {
                    var registers = new RegistersWindow(reader, new StandardDetailsRepository("Server=none;Database=none"),
                        new KorStandardsPromoterRepository("Server=none;Database=none"), gatekeeper, "jd@korstructural.com", showProposals: true);
                    seen += $"|{registers.ProposalsTab.IsSelected}|{registers.ProposalsShowing}|{registers.AcceptProposalButton.Visibility}|{registers.DeclineProposalButton.Visibility}";
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The windows were not built within a minute.");
        Assert.True(failure is null, $"A window failed: {failure}");
        Assert.Equal("Collapsed|Collapsed|Save|False|Visible|Visible|Collapsed|Attach the drawing (required)|Propose|Propose a detail|True"
            + "|Suggest a change|Suggest a change to KOR-D-01001|Collapsed|Visible|KOR-D-01001|Sill angle|What should change?|Attach a markup (optional)"
            + "|Gatekeeper (2)  \u25BE|2 open|Gatekeeper  \u25BE|"
            + "|True|open|Visible|Visible|True|mine|Collapsed|Collapsed", seen);
    }

    /// <summary>Ian 22 Dec (Griffin 4): the three registers are the gatekeeper's. COMPARES, on built windows, for a gatekeeper and for
    /// anyone else, opened as the registers, as Gatekeeper > Proposals and as Tools > My proposals: the title and heading, which tab
    /// headers are shown, the tab selected, what the Proposals list starts on, whether the Show box is there, and the subtitle.
    /// DOES NOT: read a database (what the proposals-only view loads is in the live walk: the three register lists stay empty), or look
    /// at the window (pictured in the live walk). Same-class fault it would miss: a fifth tab added later and not collapsed in this view.</summary>
    [Fact]
    public void The_registers_are_the_gatekeepers_and_everyone_else_gets_their_proposals_alone()
    {
        var seen = new List<string>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                foreach (var (who, gatekeeper, showProposals, proposalsOnly) in new[]
                {
                    ("gatekeeper, registers", true, false, false), ("gatekeeper, proposals", true, true, false), ("gatekeeper, my proposals", true, true, true),
                    ("engineer, registers", false, false, false), ("engineer, my proposals", false, true, true),
                })
                {
                    var registers = new RegistersWindow(new KorStandardsReadRepository("Server=none;Database=none"), new StandardDetailsRepository("Server=none;Database=none"),
                        new KorStandardsPromoterRepository("Server=none;Database=none"), gatekeeper, "jd@korstructural.com", showProposals: showProposals, proposalsOnly: proposalsOnly);
                    var tabs = ((System.Windows.Controls.TabControl)registers.ProposalsTab.Parent).Items.Cast<System.Windows.Controls.TabItem>().ToList();
                    seen.Add($"{who}: {registers.Title} / {registers.TitleText.Text}; tabs {string.Join(", ", tabs.Where(t => t.Visibility == Visibility.Visible).Select(t => t.Header))}"
                        + $"; selected {tabs.FirstOrDefault(t => t.IsSelected)?.Header ?? "none yet (the first, once shown)"}; lists {registers.ProposalsShowing}; Show box {registers.ProposalsShowCombo.Visibility}; {registers.SubtitleText.Text}");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The windows were not built within a minute.");
        Assert.True(failure is null, $"A window failed: {failure}");
        const string Four = "Details Register, Components Register, Catalogue history, Proposals";
        Assert.Equal(new[]
        {
            $"gatekeeper, registers: Registers and catalogue history / Registers and catalogue history; tabs {Four}; selected none yet (the first, once shown); lists open; Show box Visible; {RegistersWindow.Subtitle(true)}",
            $"gatekeeper, proposals: Registers and catalogue history / Registers and catalogue history; tabs {Four}; selected Proposals; lists open; Show box Visible; {RegistersWindow.Subtitle(true)}",
            "gatekeeper, my proposals: My proposals / My proposals; tabs ; selected Proposals; lists mine; Show box Visible; "
                + "What people proposed for the catalogue. It opens on your own; the box above the list changes it to the open ones to decide, or all of them.",
            "engineer, registers: My proposals / My proposals; tabs ; selected Proposals; lists mine; Show box Collapsed; What you proposed for the catalogue. The gatekeeper decides each one.",
            "engineer, my proposals: My proposals / My proposals; tabs ; selected Proposals; lists mine; Show box Collapsed; What you proposed for the catalogue. The gatekeeper decides each one.",
        }, seen);
    }

    /// <summary>Lead 20 Dec (#157055, Ian "please fix if something is broken"): every Proposals column cuts with "..." and shows its whole
    /// text on hover (TrimmedCell), and the summary and the hint sit in DockPanels so they wrap inside the window instead of being cut.
    /// Does not cover how wide the window is drawn (looked at in the running app, shots 14-16).</summary>
    [Fact]
    public void Every_proposals_column_shows_its_whole_text_and_the_lines_wrap()
    {
        string seen = "";
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var registers = new RegistersWindow(new KorStandardsReadRepository("Server=none;Database=none"), new StandardDetailsRepository("Server=none;Database=none"),
                    new KorStandardsPromoterRepository("Server=none;Database=none"), true, "jd@korstructural.com", showProposals: true);
                var trimmed = registers.FindResource("TrimmedCell");
                var columns = registers.ProposalsGrid.Columns.OfType<System.Windows.Controls.DataGridTextColumn>().ToList();
                seen = $"{columns.Count}|{string.Join(",", columns.Where(c => !ReferenceEquals(c.ElementStyle, trimmed)).Select(c => c.Header))}"
                    + $"|{registers.ProposalsSummary.Parent?.GetType().Name}|{registers.ProposalHint.Parent?.GetType().Name}";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The window was not built within a minute.");
        Assert.True(failure is null, $"The window failed: {failure}");
        Assert.Equal("8||DockPanel|DockPanel", seen);
    }

    /// <summary>Before db 211 is applied the app reads no proposal table: the list and the count come back null (the tab says so in
    /// words), never an exception. After 211 they come back as rows. Read-only on live KorStandards.</summary>
    [LiveProposalsReadFact]
    public async Task Proposals_read_as_not_installed_or_as_rows_never_as_an_error()
    {
        var reader = new KorStandardsReadRepository(OfficeConn("KorStandardsDb"));
        var rows = await reader.LoadProposalsAsync(openOnly: true, proposedBy: null);
        var count = await reader.CountOpenProposalsAsync();
        Assert.Equal(rows is null, count is null);
        if (rows is not null) Assert.Equal(rows.Count, count);
    }

    private static string OfficeConn(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }

    private sealed class LiveProposalsReadFactAttribute : FactAttribute
    {
        public LiveProposalsReadFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_PROPOSALS_LIVE") != "1")
                Skip = "Reads live KorStandards (read-only); set KOR_PROPOSALS_LIVE=1 to run.";
        }
    }

    private static string[] MenuLines(System.Windows.Controls.Button button, bool visibleOnly)
        => button.ContextMenu!.Items.Cast<System.Windows.Controls.Control>().Where(x => !visibleOnly || x.Visibility == Visibility.Visible)
            .Select(x => x is System.Windows.Controls.MenuItem item ? ((string)item.Header).TrimEnd('.') : "-").ToArray();

    [Fact]
    public void A_long_tools_action_shows_a_busy_band_and_turns_tools_off()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-intake-screens");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        string during = "", after = "";

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                // Built, never shown: Loaded (the database) never runs.
                var window = new StandardDetailsWindow();
                window.ShowLongRunning("Saving the MASTER's layout to the office sets: about 4 minutes the first time. Nothing changes in Revit.");
                during = $"{window.LongRunningPanel.Visibility}|{window.LongRunningBar.IsIndeterminate}|{window.ToolsButton.IsEnabled}|{window.AddDetailButton.IsEnabled}|{window.IsLongRunning}";

                var root = (FrameworkElement)window.Content;
                var size = new Size(window.Width, window.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(outputDirectory, "standard-details-busy.png"))) encoder.Save(stream);

                window.EndLongRunning();
                after = $"{window.LongRunningPanel.Visibility}|{window.ToolsButton.IsEnabled}|{window.AddDetailButton.IsEnabled}|{window.IsLongRunning}";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Rendering the busy band did not finish within two minutes.");
        Assert.True(failure is null, $"The busy band failed: {failure}");
        Assert.Equal("Visible|True|False|False|True", during);
        Assert.Equal("Collapsed|True|True|False", after);
    }

    [Fact]
    public void Counts_read_singular_and_plural()
    {
        Assert.Equal("1 sheet", StandardDetailsWindow.Plural(1, "sheet"));
        Assert.Equal("1 collection", StandardDetailsWindow.Plural(1, "collection"));
        Assert.Equal("57 sheets", StandardDetailsWindow.Plural(57, "sheet"));
        Assert.Equal("0 parts", StandardDetailsWindow.Plural(0, "part"));
    }

    [Fact]
    public void Long_tools_actions_say_their_measured_time()
    {
        // walk 2, 8 Dec: Save layout 12:08:35-12:14:04 (5.5 min), Publish to Master 10:12-10:32 (20 min)
        Assert.Equal("about 5-6 minutes", StandardDetailsWindow.SaveLayoutDuration);
        Assert.Equal("about 20 minutes", StandardDetailsWindow.PublishDuration);
    }

    /// <summary>Walk 2, 8 Dec: after Find sets, choosing "New set…" left the chosen set's instructions in the box, and Add to
    /// set (which reads the box) would have saved them with the new set. Instructions typed before any set was shown stay.</summary>
    [Fact]
    public void A_new_set_does_not_inherit_the_previous_sets_instructions()
    {
        Exception? failure = null;
        string withSet = "", afterNew = "", typedKept = "", newLabel = "", afterOffice = "";
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var apply = typeof(SheetComposerWindow).GetMethod("ApplySetChoices", Private)!;
                SheetComposerWindow Build() => new(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), null,
                    canPublish: false, projectSetWriter: new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;"),
                    canContribute: true, actorIdentity: "test");

                var window = Build();
                window.ProjectNumberBox.Text = "30816-02";
                var set = new ProjectSetRow(41, "job", "30816-02", "Typical details", "Use the project's own grid lines.", 3);
                apply.Invoke(window, new object?[] { new[] { set }, set.Id });
                withSet = window.ProjectInstructionsBox.Text;
                window.SetCombo.SelectedItem = window.SetCombo.Items[window.SetCombo.Items.Count - 1]; // "New set…", as a user picks it
                afterNew = window.ProjectInstructionsBox.Text;
                newLabel = window.NewSetNameBox.Visibility.ToString();

                // Review 4935: a set chosen, the office sets opened and closed again - the set's instructions come back with the job,
                // the choices are empty ("New set…" until Find sets), so they must not stay for Add to set to give a new set.
                var gatekeeper = new SheetComposerWindow(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), null,
                    canPublish: true, projectSetWriter: new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;"),
                    canContribute: true, actorIdentity: "test");
                gatekeeper.ProjectNumberBox.Text = "30816-02";
                apply.Invoke(gatekeeper, new object?[] { new[] { set }, set.Id });
                gatekeeper.OfficeSetsCheckBox.IsChecked = true;
                gatekeeper.OfficeSetsCheckBox.IsChecked = false;
                afterOffice = $"{gatekeeper.ProjectNumberBox.Text}|{gatekeeper.ProjectInstructionsBox.Text}|{gatekeeper.SetCombo.SelectedItem}";

                // Typed before any set was shown: the user's own, kept when the (empty) choices are applied.
                var fresh = Build();
                fresh.ProjectNumberBox.Text = "30816-03";
                fresh.ProjectInstructionsBox.Text = "Typed by the engineer.";
                apply.Invoke(fresh, new object?[] { Array.Empty<ProjectSetRow>(), null });
                typedKept = fresh.ProjectInstructionsBox.Text;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The composer did not build within a minute.");
        Assert.True(failure is null, $"The composer failed: {failure}");
        Assert.Equal("Use the project's own grid lines.", withSet);
        Assert.Equal("", afterNew);
        Assert.Equal("Visible", newLabel);
        Assert.Equal("Typed by the engineer.", typedKept);
        Assert.Equal("30816-02||New set…", afterOffice);
    }

    /// <summary>Row 9672: Retire set takes the chosen set out of the list once detail.RetireProjectSet says yes, leaves it when the
    /// procedure refuses, and is gated by the SET's owner: a contributor can retire a job set, never an office set (the procedure
    /// is not even called). The database is stood in for by the window's retire call; the real procedure is the live test in
    /// ProjectSetTests. Not covered: the modal reason dialog itself (its rule is ReasonRefusal, tested there; it is rendered).</summary>
    [Fact]
    public void Retire_set_removes_the_set_from_the_list_and_is_gated_by_the_sets_owner()
    {
        var outcome = RunOnDispatcher(async dispatcher =>
        {
            if (Application.Current is null) _ = new Application();
            Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
            });
            const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var apply = typeof(SheetComposerWindow).GetMethod("ApplySetChoices", Private)!;
            var retireField = typeof(SheetComposerWindow).GetField("_retireProjectSet", Private)!;
            var calls = new List<string>();
            SheetComposerWindow Build(bool canPublish, bool refuse)
            {
                var w = new SheetComposerWindow(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), null,
                    canPublish: canPublish, projectSetWriter: new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;"),
                    canContribute: true, actorIdentity: "contributor@kor");
                retireField.SetValue(w, (Func<int, string, string, Task<(bool ok, string message)>>)((id, reason, by) =>
                {
                    calls.Add($"{id}|{reason}|{by}");
                    return Task.FromResult(refuse
                        ? (false, "RetireProjectSet: that project set does not exist or is already retired.")
                        : (true, "Set retired."));
                }));
                return w;
            }

            static string Listed(SheetComposerWindow w) => string.Join(";", System.Linq.Enumerable.Cast<object>(w.SetCombo.Items));

            // A contributor, one job set chosen: the button is on; retiring it empties the list down to "New set…".
            var mistake = new ProjectSetRow(77, "job", "30816-02", "Saved by mistake", "", 1);
            var window = Build(canPublish: false, refuse: false);
            window.ProjectNumberBox.Text = "30816-02";
            apply.Invoke(window, new object?[] { new[] { mistake }, mistake.Id });
            var enabledBefore = window.RetireSetButton.IsEnabled;
            var retired = await window.RetireSetAsync(mistake, "Saved under the wrong project number.");
            var after = $"{retired.ok}|{Listed(window)}|{window.RetireSetButton.IsEnabled}|{window.SummaryText.Text}";

            // The procedure refuses: nothing leaves the list, and its words come back.
            var refusing = Build(canPublish: false, refuse: true);
            refusing.ProjectNumberBox.Text = "30816-02";
            apply.Invoke(refusing, new object?[] { new[] { mistake }, mistake.Id });
            var refused = await refusing.RetireSetAsync(mistake, "Saved under the wrong project number.");
            var afterRefusal = $"{refused.ok}|{refused.message}|{Listed(refusing)}";

            // An office set in front of a contributor (not a publisher): the button is off and the procedure is never called.
            var office = new ProjectSetRow(5, "office", "office", "Concrete standard sheets", "", 12);
            var contributor = Build(canPublish: false, refuse: false);
            apply.Invoke(contributor, new object?[] { new[] { office }, office.Id });
            var officeByContributor = $"{contributor.RetireSetButton.IsEnabled}|{(await contributor.RetireSetAsync(office, "The gatekeeper should decide this one.")).ok}|{Listed(contributor)}";

            // The gatekeeper may retire an office set, and is told it left the office standard sheets (not "project office").
            var gatekeeper = Build(canPublish: true, refuse: false);
            apply.Invoke(gatekeeper, new object?[] { new[] { office }, office.Id });
            var officeByGatekeeper = $"{gatekeeper.RetireSetButton.IsEnabled}|{(await gatekeeper.RetireSetAsync(office, "Superseded by the 2027 office sheets.")).ok}|{gatekeeper.SummaryText.Text}";

            // Other sets remain: the retired one goes, the first left is chosen, and a sheet of the retired set that was open on
            // the canvas is forgotten (Update in set must not aim at a retired set).
            var keep = new ProjectSetRow(78, "job", "30816-02", "Typical details", "", 2);
            var several = Build(canPublish: false, refuse: false);
            several.ProjectNumberBox.Text = "30816-02";
            apply.Invoke(several, new object?[] { new[] { keep, mistake }, mistake.Id });
            typeof(SheetComposerWindow).GetField("_openSheetId", Private)!.SetValue(several, (int?)501);
            typeof(SheetComposerWindow).GetField("_openSheetSetId", Private)!.SetValue(several, (int?)mistake.Id);
            await several.RetireSetAsync(mistake, "Saved under the wrong project number.");
            var severalAfter = $"{Listed(several)}|{several.SetCombo.SelectedItem}|{typeof(SheetComposerWindow).GetField("_openSheetId", Private)!.GetValue(several) is null}|{several.RetireSetButton.IsEnabled}";

            // "New set…" chosen: nothing to retire.
            var fresh = Build(canPublish: false, refuse: false);
            apply.Invoke(fresh, new object?[] { Array.Empty<ProjectSetRow>(), null });
            var nothingChosen = $"{fresh.RetireSetButton.IsEnabled}";

            return new[] { $"{enabledBefore}", after, afterRefusal, officeByContributor, officeByGatekeeper, nothingChosen, string.Join(",", calls), severalAfter };
        });

        Assert.Equal("True", outcome[0]);
        Assert.Equal("True|New set…|False|Retired the set \"Saved by mistake\": it is no longer listed for project 30816-02. Its sheets stay in the record.", outcome[1]);
        Assert.Equal("False|RetireProjectSet: that project set does not exist or is already retired.|Saved by mistake  (1 sheet);New set…", outcome[2]);
        Assert.Equal("False|False|Concrete standard sheets  (12 sheets);New set…", outcome[3]);
        Assert.Equal("True|True|Retired the set \"Concrete standard sheets\": it is no longer listed for the office standard sheets. Its sheets stay in the record.", outcome[4]);
        Assert.Equal("False", outcome[5]);
        // Exactly four calls reached the database stand-in - the job set, the refused one, the gatekeeper's office set and the
        // set among several - with the reason and actor; the contributor's office-set attempt never did.
        Assert.Equal("77|Saved under the wrong project number.|contributor@kor,77|Saved under the wrong project number.|contributor@kor,"
            + "5|Superseded by the 2027 office sheets.|contributor@kor,77|Saved under the wrong project number.|contributor@kor", outcome[6]);
        Assert.Equal("Typical details  (2 sheets);New set…|Typical details  (2 sheets)|True|True", outcome[7]);
    }

    [Fact]
    public void The_retire_set_dialog_words_an_office_set_as_the_office_standard_sheets()
    {
        Exception? failure = null;
        string job = "", office = "";
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current is null) _ = new System.Windows.Application();
                System.Windows.Application.Current!.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                string Words(ProjectSetRow set)
                {
                    var w = RetireDetailWindow.ForProjectSet(set);
                    return w.PromptText.Text + "|" + w.WarningText.Text;
                }

                job = Words(new ProjectSetRow(77, "job", "30816-02", "Saved by mistake", "", 1));
                office = Words(new ProjectSetRow(5, "office", "office", "Concrete standard sheets", "", 12));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The dialog did not build within a minute.");
        Assert.True(failure is null, $"The dialog failed: {failure}");
        Assert.StartsWith("Project 30816-02, 1 sheet.|It leaves the set list for this project,", job);
        Assert.StartsWith("An office standard set, 12 sheets.|It leaves the set list of the office standard sheets,", office);
        Assert.DoesNotContain("project", office);
    }

    // ---- Walk 9 Dec (row 9677) ----

    /// <summary>The Parts header accounts for every part: 313 parts, 288 approved, read "0 retired" with 25 nowhere, because a
    /// part is never labelled Retired. Held counts as pending; rejected appears only when there is one.</summary>
    [Fact]
    public void The_parts_header_accounts_for_every_part()
    {
        var labels = new List<string?>();
        labels.AddRange(System.Linq.Enumerable.Repeat<string?>("Approved", 288));
        labels.AddRange(System.Linq.Enumerable.Repeat<string?>("Pending", 20));
        labels.AddRange(System.Linq.Enumerable.Repeat<string?>("Held", 5));
        Assert.Equal("313 parts  ·  288 approved  ·  25 pending", StandardDetailsWindow.PartsSummary(labels));

        labels.Add("Rejected");
        Assert.Equal("314 parts  ·  288 approved  ·  25 pending  ·  1 rejected", StandardDetailsWindow.PartsSummary(labels));
        Assert.Equal("1 part  ·  1 approved  ·  0 pending", StandardDetailsWindow.PartsSummary(new string?[] { "Approved" }));
        Assert.Equal("No parts", StandardDetailsWindow.PartsSummary(Array.Empty<string?>()));
    }

    /// <summary>The Registers words: the subtitle says read-only only when Approve and Reject are not there; the history headers
    /// are words for every column either history query returns (KorStandardsReadRepository.LoadReviewHistoryAsync); a history
    /// time is the viewer's local wall time, with no offset tacked on.</summary>
    [Fact]
    public void The_registers_words_match_what_the_window_offers()
    {
        Assert.DoesNotContain("Read-only", RegistersWindow.Subtitle(true));
        Assert.Contains("approve or reject", RegistersWindow.Subtitle(true));
        Assert.StartsWith("Read-only view", RegistersWindow.Subtitle(false));

        var reviewColumns = new[] { "DetailNumber", "Title", "ToConfidence", "ChangedBy", "ChangedAtUtc", "Basis" };
        var catalogueColumns = new[] { "DetailNumber", "Field", "FromValue", "ToValue", "ChangedBy", "ChangedAtUtc", "Basis" };
        foreach (var column in System.Linq.Enumerable.Concat(reviewColumns, catalogueColumns))
        {
            var header = RegistersWindow.HistoryHeader(column);
            Assert.True(column == "Title" || header != column, $"{column} is shown under its field name");
            Assert.DoesNotContain("Utc", header);
        }

        var at = new DateTimeOffset(2026, 12, 8, 10, 32, 1, TimeSpan.FromHours(-7));
        Assert.Equal(at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), RegistersWindow.HistoryTime(at));
        Assert.DoesNotContain("-07:00", RegistersWindow.HistoryTime(at));
        Assert.Equal("", RegistersWindow.HistoryTime(DBNull.Value));
        var bare = new DateTime(2026, 12, 8, 17, 32, 0, DateTimeKind.Unspecified);
        Assert.Equal(new DateTimeOffset(bare, TimeSpan.Zero).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            RegistersWindow.HistoryTime(bare));
    }

    /// <summary>The 9 Dec walk's look-and-feel fixes, read off built windows (never shown, so no database is read): a disabled
    /// Approve is grey with grey text and an enabled one green with white (it was the same green at 45% opacity); the Registers
    /// subtitle follows the approver's buttons; the cut columns (Registers Title, Label, Family; the composer's View) end in an
    /// ellipsis on one line instead of being clipped or wrapping. Rendered to kor-intake-screens/approve-off-on.png.
    /// Not covered: how wide a column ends up at a given window size, and the hidden usage/link columns' visibility, which is
    /// set from loaded rows (LoadDetailsAsync/LoadComponentsAsync read the database). A same-class fault it would NOT catch: a
    /// new column added later without the TrimmedCell style.</summary>
    [Fact]
    public void Off_looks_off_and_cut_text_says_so()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-intake-screens");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        Color offFill = default, onFill = default, offText = default, onText = default;
        string subtitle = "", trims = "", composerView = "";
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                // Merged once: the suite shares one Application, and the other tests here add it on every run.
                var theme = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute);
                if (!System.Linq.Enumerable.Any(Application.Current!.Resources.MergedDictionaries, d => d.Source == theme))
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = theme });

                var window = new StandardDetailsWindow();
                var style = (Style)window.FindResource("ApproveButtonStyle");
                (System.Windows.Controls.Button Button, System.Windows.Controls.TextBlock Text) Make(bool enabled)
                {
                    var text = new System.Windows.Controls.TextBlock { Text = "✓  Approve", FontSize = 13.5 };
                    return (new System.Windows.Controls.Button { Style = style, Content = text, IsEnabled = enabled }, text);
                }

                var off = Make(false);
                var on = Make(true);
                var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Background = Brushes.White };
                row.Children.Add(off.Button);
                row.Children.Add(new System.Windows.Controls.Border { Width = 20 });
                row.Children.Add(on.Button);
                row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                row.Arrange(new Rect(row.DesiredSize));
                row.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(row.ActualWidth), (int)Math.Ceiling(row.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(row);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(outputDirectory, "approve-off-on.png"))) encoder.Save(stream);

                Color Pixel(System.Windows.Controls.Button b)
                {
                    // Inside the border, left of the text, half-way down: the fill.
                    var at = b.TranslatePoint(new Point(6, b.ActualHeight / 2), row);
                    var px = new byte[4];
                    bitmap.CopyPixels(new Int32Rect((int)at.X, (int)at.Y, 1, 1), px, 4, 0);
                    return Color.FromArgb(px[3], px[2], px[1], px[0]);
                }

                offFill = Pixel(off.Button);
                onFill = Pixel(on.Button);
                offText = ((SolidColorBrush)off.Text.Foreground).Color;
                onText = ((SolidColorBrush)on.Text.Foreground).Color;

                const string Cs = "Server=.;Database=x;Integrated Security=true;";
                var registers = new RegistersWindow(new KorStandardsReadRepository(Cs), new StandardDetailsRepository(Cs),
                    new KorStandardsPromoterRepository(Cs), canApproveReject: true, actorIdentity: "test");
                subtitle = registers.SubtitleText.Text;
                string Trim(System.Windows.Controls.DataGrid grid, string header)
                {
                    var column = (System.Windows.Controls.DataGridTextColumn)System.Linq.Enumerable.Single(grid.Columns, c => (string)c.Header == header);
                    var probe = new System.Windows.Controls.TextBlock { Style = column.ElementStyle };
                    return $"{header}:{probe.TextTrimming}/{probe.TextWrapping}";
                }

                trims = string.Join(",", Trim(registers.DetailsGrid, "Title"), Trim(registers.ComponentsGrid, "Label"), Trim(registers.ComponentsGrid, "Family"));

                var composer = new SheetComposerWindow(new KorStandardsReadRepository(Cs), null, canPublish: false,
                    projectSetWriter: new KorStandardsPromoterRepository(Cs), canContribute: true, actorIdentity: "test");
                // Row 10472: Find details is the main window's own browser now (its columns are the Details tab's), so the composer's View
                // column, cut with an ellipsis, went with its list.
                composerView = ReferenceEquals(composer.DetailsGrid, composer.FindBrowser.DocumentsGrid)
                    ? "shared browser" + (composer.DetailsGrid.Columns.Any(c => c.Header as string == "View") ? ", View" : "")
                    : Trim(composer.DetailsGrid, "View");
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The windows did not build within a minute.");
        Assert.True(failure is null, $"The windows failed: {failure}");

        // Off: grey (no channel stands out by more than a few steps), grey text. On: green, white text.
        Assert.True(Math.Abs(offFill.G - offFill.R) < 16 && Math.Abs(offFill.G - offFill.B) < 16, $"a disabled Approve is not grey: {offFill}");
        Assert.True(onFill.G > onFill.R + 60, $"an enabled Approve is not green: {onFill}");
        Assert.Equal(Color.FromRgb(0x8A, 0x93, 0x9C), offText);
        Assert.Equal(Colors.White, onText);
        Assert.DoesNotContain("Read-only", subtitle);
        Assert.Equal("Title:CharacterEllipsis/NoWrap,Label:CharacterEllipsis/NoWrap,Family:CharacterEllipsis/NoWrap", trims);
        Assert.Equal("shared browser", composerView);
    }

    /// <summary>15 Dec walk: Compose Sheet silently kept the main window's discipline chip and type list, so with Steel on it
    /// offered 28 of 573 and a concrete number found nothing. The composer must have no way to be given a filter it does not show.
    /// The same thing on the real windows is StandardDetailsLiveRenderTests.Compose_Sheet_opened_from_Steel_offers_every_discipline.</summary>
    [Fact]
    public void Compose_Sheet_cannot_be_given_a_filter_it_does_not_show()
    {
        var window = typeof(SheetComposerWindow).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Single();
        var read = typeof(KorStandardsReadRepository).GetMethod(nameof(KorStandardsReadRepository.LoadSheetComposerDetailsAsync),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal("catalogRepository,composer,canPublish,projectSetWriter,canContribute,actorIdentity,officeDocument,session", // F01: the MASTER file name, not a filter
            string.Join(",", window.GetParameters().Select(p => p.Name)));
        // Row 10472: the main window's session is handed over for the ticks and the saved view - it holds no chip and no type (those are each
        // browser's own, so Find details opens on All). Row 10472 W4: and the subject groups read once for both (Groups, LoadGroups) - a
        // grouping of the list, not a filter: every detail read stays listed.
        Assert.Equal("Groups,LoadGroups,Picks,View", string.Join(",", typeof(DetailsBrowserSession).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).Select(p => p.Name).OrderBy(x => x)));
        Assert.Equal("query", string.Join(",", read.GetParameters().Select(p => p.Name)));
    }

    /// <summary>A search that finds nothing says so, and the master assignments check (ticked here, its bridge unreachable) does not
    /// write over it; a search that finds something still gets the check's line. The catalogue read is stood in for.</summary>
    [Fact]
    public void Compose_Sheet_says_when_a_search_finds_nothing()
    {
        var lines = RunOnDispatcher(async dispatcher =>
        {
            if (Application.Current is null) _ = new Application();
            Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
            });
            // A bridge root that is a FILE: queuing the first command fails at once, as an unreachable bridge would in the end.
            var notAFolder = Path.GetTempFileName();
            try
            {
                var composer = new StandardDetailsSheetComposer(new DrafterBridgeClient(notAFolder),
                    new StandardDetailsMasterPublishOptions("authoring.rvt", "master.rvt", notAFolder));
                var window = new SheetComposerWindow(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), composer, canPublish: true);
                typeof(SheetComposerWindow).GetField("_loadDetails", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(window, (Func<string, Task<IReadOnlyList<SheetComposerDetailRow>>>)(search => Task.FromResult<IReadOnlyList<SheetComposerDetailRow>>(
                        search is "01300" ? Array.Empty<SheetComposerDetailRow>() : new[] { new SheetComposerDetailRow("KOR-D-01004", "Footing", "Concrete", "typical", "Footing") })));

                async Task<string> Search(string text, bool checkMaster)
                {
                    window.MasterAssignmentsCheckBox.IsChecked = checkMaster;
                    window.SearchBox.Text = text;
                    await window.LoadDetailsAsync();
                    return window.SummaryText.Text;
                }

                return new[] { await Search(" 01300 ", false), await Search("01300", true), await Search("footing", false), await Search("footing", true) };
            }
            finally { File.Delete(notAFolder); }
        });

        Assert.Equal("No approved detail matches \"01300\".", lines[0]);
        Assert.Equal("No approved detail matches \"01300\".", lines[1]);
        Assert.Equal("Matches: 1 approved detail.", lines[2]);
        Assert.StartsWith("Matches: 1 approved detail. Occupancy check unavailable", lines[3]);
    }

    /// <summary>Row 10472 (Ian 22 Dec #159021, ruling 4): on a window whose person is no gatekeeper (here: built, no role read yet - the same
    /// state as anyone the role test refuses) the Parts tab is collapsed; checking it all the same checks Details; and parts mode itself
    /// is refused where it is set, so a route written later cannot reach it. The stale "the next parts render adds it" sentence is gone.
    /// DOES NOT: read a role (StandardDetailsAccessPolicy) or the gatekeeper's side - the live walk does both with real roles.</summary>
    [Fact]
    public void The_parts_tab_is_hidden_and_refused_for_anyone_who_is_no_gatekeeper()
    {
        string seen = "";
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var window = new StandardDetailsWindow(); // built, never shown: Loaded (the database) never runs
                seen = $"{window.PartsTab.Visibility}";
                window.PartsTab.IsChecked = true;
                seen += $"|parts {window.PartsTab.IsChecked}|details {window.DetailsTab.IsChecked}";
                const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(StandardDetailsWindow).GetMethod("SetCatalogMode", Private)!.Invoke(window, new object[] { true, false });
                seen += $"|mode {typeof(StandardDetailsWindow).GetField("_partsMode", Private)!.GetValue(window)}";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The window was not built within a minute.");
        Assert.True(failure is null, $"The window failed: {failure}");
        Assert.Equal("Collapsed|parts False|details True|mode False", seen);

        var source = File.ReadAllText(Path.Combine(SourceFolder(), "StandardDetailsWindow.xaml.cs"));
        Assert.DoesNotContain("next parts render", source);
        Assert.Contains("\"No picture of this part is stored.\"", source);
    }

    // ---- The Details browser on its own (cleanup before V42, ledger rows 39-52): shown off the screen with rows of the test's own, no
    //      database. What these do NOT cover: the real catalogue's widths and words (the live walk's pictures), and the composer's own
    //      window around the compact browser (ComposeGuideWindowTests). ----

    private static DocumentRow Line(DetailsBrowserSession session, int n, string discipline, bool ready = true) => new()
    {
        Picks = session.Picks, IsDetail = true, DetailNumber = $"KOR-D-{n:00000}", Title = $"TYPICAL DETAIL NUMBER {n} WITH A TITLE LONG ENOUGH TO WRAP ON A SMALL TILE",
        Discipline = discipline, GroupName = discipline, Kind = "typical", StatusLabel = ready ? "Approved" : "Pending", ShowsStatus = false,
        NotReadyText = ready ? "" : "Not ready yet", CapturedDay = "18 Dec 2026",
    };

    private static List<DocumentRow> Lines(DetailsBrowserSession session, int count, Func<int, bool>? ready = null)
        => Enumerable.Range(1, count).Select(n => Line(session, n, n % 2 == 1 ? "Concrete" : "Steel", ready?.Invoke(n) ?? true)).ToList();

    /// <summary>A browser in a window off the screen, on its own STA thread. <paramref name="before"/> runs before it is shown (MakeCompact
    /// must). The saved view goes to a file of the test's own, never the view of whoever runs it.</summary>
    private static void WithBrowser(Action<Window, DetailsBrowser> steps, Action<DetailsBrowser>? before = null, double width = 1200, double height = 700)
    {
        Exception? failure = null;
        var usual = StandardDetailsView.StatePath;
        StandardDetailsView.StatePath = Path.Combine(Path.GetTempPath(), $"kor-sd-view-{Guid.NewGuid():N}.json");
        var thread = new Thread(() =>
        {
            Window? window = null;
            try
            {
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var theme = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute);
                if (!Application.Current!.Resources.MergedDictionaries.Any(d => d.Source == theme))
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = theme });
                var browser = new DetailsBrowser { LoadArt = _ => Task.FromResult<byte[]?>(null) };
                before?.Invoke(browser);
                window = new Window
                {
                    Content = browser, Left = -20000, Top = -20000, Width = width, Height = height,
                    ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                browser.IsReady = true;
                steps(window, browser);
            }
            catch (Exception ex) { failure = ex; }
            finally { window?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var ended = thread.Join(TimeSpan.FromMinutes(2));
        try { File.Delete(StandardDetailsView.StatePath); } catch (IOException) { /* a stray temp file is no fault of the browser */ }
        StandardDetailsView.StatePath = usual;
        Assert.True(ended, "The browser's steps did not finish within two minutes.");
        Assert.True(failure is null, $"The browser failed: {failure}");
    }

    private static void Settle(int milliseconds = 300) => StandardDetailsLiveRenderTests.Pump(() => false, TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>What a test read, written beside its pictures (xUnit cuts a long line short).</summary>
    private static void Said(string name, IEnumerable<string> lines)
    {
        var folder = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, name), lines);
    }

    private static void Picture(Window window, string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "kor-standard-details-live");
        Directory.CreateDirectory(folder);
        StandardDetailsLiveRenderTests.Render(window, Path.Combine(folder, name));
    }

    private static List<System.Windows.Controls.TextBlock> Texts(DependencyObject under, string text)
        => StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.TextBlock>(under).Where(x => x.IsVisible && x.Text == text).ToList();

    /// <summary>Ledger rows 39, 40, 41. A thumbnail's tick says what it does under the pointer in both hosts (the markup bound to a
    /// property WPF could not read, so it said nothing); the compact host's list tick has its name for a screen reader; and the line under
    /// the status says what it is: the capture day in the window, the current sheet in the composer.
    /// DOES NOT cover: the words the composer itself gives (SheetComposerWindow sets CompactTickTip), nor a tooltip actually opening under a
    /// mouse. Same-class fault it would miss: another markup binding to an internal property of the browser (XamlBindingPathTests reads
    /// names, not their visibility).</summary>
    [Fact]
    public void The_ticks_and_the_line_under_the_status_say_what_they_are()
    {
        var seen = new List<string>();
        foreach (var compact in new[] { false, true })
            WithBrowser((window, browser) =>
            {
                var session = browser.Session;
                browser.Rows = Lines(session, 6);
                browser.ShowSections(null, "");
                StandardDetailsLiveRenderTests.Pump(() => StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.CheckBox>(browser.ThumbnailList).Any(x => x.IsVisible), TimeSpan.FromSeconds(10));
                var tileTick = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.CheckBox>(browser.ThumbnailList).First(x => x.IsVisible);
                seen.Add($"{(compact ? "compact" : "window")} tile tick: {((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(tileTick)).ToolTip ?? "(none)"} / {System.Windows.Automation.AutomationProperties.GetName(tileTick)}");

                if (compact) browser.IndividualSwitch.IsChecked = true; // in a compact host the thumbnails take the list's place
                browser.ListStatusColumn.Visibility = Visibility.Visible;
                StandardDetailsLiveRenderTests.Pump(() => Texts(browser.DocumentsGrid, "18 Dec 2026").Count > 0, TimeSpan.FromSeconds(10));
                var listTick = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.CheckBox>(browser.DocumentsGrid).First(x => x.IsVisible && x.DataContext is DocumentRow);
                seen.Add($"{(compact ? "compact" : "window")} list tick: {((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(listTick)).ToolTip ?? "(none)"} / {System.Windows.Automation.AutomationProperties.GetName(listTick)}");
                seen.Add($"{(compact ? "compact" : "window")} day: {Texts(browser.DocumentsGrid, "18 Dec 2026").Select(x => x.ToolTip ?? "(none)").First()}");
            }, before: compact ? b => { b.CompactTickTip = "Tick to put it on this sheet."; b.MakeCompact(); } : null);

        Assert.Equal(new[]
        {
            "window tile tick: Tick to add it to your PDF / Pick KOR-D-00001",
            "window list tick: Tick to add it to your PDF / Pick KOR-D-00001",
            "window day: The day this drawing was last captured from Revit. Publishing captures it again, changed or not.",
            "compact tile tick: Tick to put it on this sheet. / Pick KOR-D-00001",
            "compact list tick: Tick to put it on this sheet. / Pick KOR-D-00001",
            "compact day: The sheet this detail is on now in the authoring model.",
        }, seen);
    }

    /// <summary>Ledger row 42 (and the direct test of SelectKeepingGroups row 54 asked for). After the list was read again by itself and the
    /// same row selected quietly, a smaller window still brings the selected row back into view (the re-read forgot the row had been in
    /// view); and a row that starts under the column headings is not "in view".
    /// DOES NOT cover: the window's own re-read (ReadCatalogueAgainAsync needs the catalogue: the live render test's "a moved catalogue
    /// mark" step) or a list in groups. Same-class fault it would miss: the row left out of view by a resize of the divider alone.</summary>
    [Fact]
    public void After_the_list_reads_itself_again_a_smaller_window_still_shows_the_selected_row()
    {
        Assert.True(DetailsBrowser.WhollyInView(rowTop: 38, rowHeight: 48, headingsFoot: 38, listHeight: 400));
        Assert.False(DetailsBrowser.WhollyInView(rowTop: 20, rowHeight: 48, headingsFoot: 38, listHeight: 400)); // its top 18 px are under the headings
        Assert.False(DetailsBrowser.WhollyInView(rowTop: 380, rowHeight: 48, headingsFoot: 38, listHeight: 400)); // its foot is under the list's
        Assert.True(DetailsBrowser.WhollyInView(rowTop: 0, rowHeight: 48, headingsFoot: 0, listHeight: 48)); // a list with no headings shown

        string seen = "";
        WithBrowser((window, browser) =>
        {
            browser.IndividualSwitch.IsChecked = true;
            browser.Rows = Lines(browser.Session, 40);
            browser.ShowSections(null, "");
            Settle();
            browser.DocumentsGrid.SelectedItem = browser.Rows[5];
            Settle();
            seen = $"chosen in view {browser.SelectedRowInView()}";

            // The minute's read: new rows, the same detail selected quietly, the list where it was (it had not been scrolled).
            var again = Lines(browser.Session, 40);
            browser.Rows = again;
            browser.ShowSections(null, "");
            browser.SelectKeepingGroups(again[5]);
            Settle();
            seen += $"; after the re-read in view {browser.SelectedRowInView()}";
            window.Height = 330;
            Settle(600);
            seen += $"; in the smaller window in view {browser.SelectedRowInView()}, selected {(browser.DocumentsGrid.SelectedItem as DocumentRow)?.DetailNumber}";
        });
        Assert.Equal("chosen in view True; after the re-read in view True; in the smaller window in view True, selected KOR-D-00006", seen);
    }

    /// <summary>Ledger row 44. A type on Details opens the groups it found; a search typed and cleared on Sheets then puts back the Sheets
    /// tab's collections only - the Details groups the type holds open stay open (one search state for both tabs closed them); clearing the
    /// type closes them again, and a collection opened before the Sheets search and closed by hand during it stays closed after it.
    /// DOES NOT cover: the window's own calls (StandardDetailsWindow.ApplyDocumentsItemsSource passes the tab and the filters: the live
    /// walk). Same-class fault it would miss: two tabs whose groups carry the same name.</summary>
    [Fact]
    public void A_search_cleared_on_one_tab_leaves_the_other_tabs_groups_as_they_are()
    {
        var seen = new List<string>();
        WithBrowser((window, browser) =>
        {
            var session = browser.Session;
            var details = Lines(session, 6);
            var groups = details.Select((x, i) => new DetailGroupMembership(x.DetailNumber, i < 3 ? "Slabs" : "Walls", i < 3 ? 1 : 2)).ToList();
            var sheets = Enumerable.Range(1, 4).Select(n => new DocumentRow { Picks = session.Picks, IsDetail = true, IsSheet = true, DetailNumber = $"KOR-D-0900{n}", Title = $"S1.0{n} TYPICAL DETAILS", GroupName = n < 3 ? "Tower D" : "Tower E" }).ToList();
            void Say(string when) => seen.Add($"{when}: {string.Join(", ", browser.OpenGroups.OrderBy(x => x, StringComparer.Ordinal))}");
            void ShowSheets(string filters)
            {
                browser.Rows = sheets;
                var view = new System.Windows.Data.ListCollectionView(sheets);
                view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(DocumentRow.GroupName)));
                browser.DocumentsGrid.ItemsSource = view;
                browser.OpenForFilters("sheets", filters);
            }

            GroupToggle Toggle(string name) => StandardDetailsLiveRenderTests.Descendants<GroupToggle>(browser.DocumentsGrid).First(x => x.IsVisible && (string)((System.Windows.Data.CollectionViewGroup)x.DataContext).Name == name);

            void ShowDetails(string filters)
            {
                browser.Rows = details;
                browser.ShowSections(groups, filters);
            }

            ShowDetails("");
            Say("details, nothing looked for");
            ShowDetails("|typical|");
            Say("details, a type");
            ShowSheets("");
            Settle();
            Toggle("Tower D").IsChecked = true; // opened by hand before the search
            Say("sheets, a collection opened");
            ShowSheets("s1|");
            Say("sheets, a search");
            Settle();
            Toggle("Tower D").IsChecked = false; // and closed by hand during it: the latest choice wins when the search is cleared
            ShowSheets("");
            Say("sheets, the search cleared");
            ShowDetails("|typical|");
            Say("back on details, the type still on");
            ShowDetails("");
            Say("details, the type cleared");
        });
        Assert.Equal(new[]
        {
            "details, nothing looked for: ",
            "details, a type: Concrete / Slabs, Concrete / Walls, Steel / Slabs, Steel / Walls",
            "sheets, a collection opened: Concrete / Slabs, Concrete / Walls, Steel / Slabs, Steel / Walls, Tower D",
            "sheets, a search: Concrete / Slabs, Concrete / Walls, Steel / Slabs, Steel / Walls, Tower D, Tower E",
            "sheets, the search cleared: Concrete / Slabs, Concrete / Walls, Steel / Slabs, Steel / Walls",
            "back on details, the type still on: Concrete / Slabs, Concrete / Walls, Steel / Slabs, Steel / Walls",
            "details, the type cleared: ",
        }, seen);
    }

    /// <summary>Ledger rows 47 and 48, one class: the list's columns did not follow the list's width. With every group closed (no row built)
    /// the title stayed at its least width and the right of the list was empty; after the list was made narrower the title kept its old
    /// width and the last column was pushed out of the list. At each step - also after a host hides or shows a column by itself - the
    /// shown columns fill the headings' row, no more and no less.
    /// DOES NOT cover: the window's own widths and its DISCIPLINE column coming and going (the live walk: Nothing_is_cut_in_a_small_window
    /// and the pictures). Same-class fault it would miss: columns right in width but drawn in the wrong order.</summary>
    [Fact]
    public void The_lists_columns_fill_the_list_whatever_is_open_and_however_wide_it_is()
    {
        var seen = new List<string>();
        WithBrowser((window, browser) =>
        {
            browser.IndividualSwitch.IsChecked = true;
            var details = Lines(browser.Session, 30);
            var groups = details.Select((x, i) => new DetailGroupMembership(x.DetailNumber, i < 15 ? "Slabs" : "Walls", i < 15 ? 1 : 2)).ToList();
            browser.Rows = details;
            browser.ShowSections(groups, "");
            void Say(string when)
            {
                Settle(500);
                var room = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter>(browser.DocumentsGrid).First().ActualWidth;
                var used = browser.DocumentsGrid.Columns.Where(x => x.Visibility == Visibility.Visible).Sum(x => x.ActualWidth);
                var headings = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(browser.DocumentsGrid).Where(x => x.IsVisible && x.ActualWidth > 0 && x.Content is string { Length: > 0 }).Select(x => (string)x.Content).ToList();
                var wanted = browser.DocumentsGrid.Columns.Where(x => x.Visibility == Visibility.Visible && x.Header is string { Length: > 0 }).Select(x => (string)x.Header).ToList();
                seen.Add($"{when}: {(Math.Abs(used - room) <= 2 ? "the columns fill the list" : FormattableString.Invariant($"columns {used:0} of {room:0}"))}{(headings.SequenceEqual(wanted) ? "" : $", headings shown [{string.Join(", ", headings)}] of [{string.Join(", ", wanted)}]")}");
            }

            Say("every group closed");
            Picture(window, "browser-columns-groups-closed.png");
            window.Width = 1400;
            Say("wider, still closed");
            StandardDetailsLiveRenderTests.Descendants<GroupToggle>(browser.DocumentsGrid).First(x => x.IsVisible).IsChecked = true;
            Say("a group opened");
            window.Width = 1000;
            Say("narrower with rows");
            Picture(window, "browser-columns-narrower.png");
            window.Width = 1300;
            Say("wider with rows");
            browser.Rows = Lines(browser.Session, 30); // read again: every group closed, no row built
            browser.ShowSections(groups, "");
            foreach (var toggle in StandardDetailsLiveRenderTests.Descendants<GroupToggle>(browser.DocumentsGrid).Where(x => x.IsChecked == true).ToList()) toggle.IsChecked = false;
            Say("closed again after a re-read");
            browser.ListStatusColumn.Visibility = Visibility.Collapsed; // a host changes a column by itself and calls nothing (the composer does)
            Say("closed, the status column hidden");
            browser.ListStatusColumn.Visibility = Visibility.Visible;
            Say("closed, the status column shown again");
        });
        Said("browser-columns.txt", seen);
        Assert.Equal(new[] { "every group closed", "wider, still closed", "a group opened", "narrower with rows", "wider with rows", "closed again after a re-read", "closed, the status column hidden", "closed, the status column shown again" }.Select(x => x + ": the columns fill the list"), seen);
    }

    /// <summary>Ledger row 49. A thumbnail that says "Not ready yet" (or, for a gatekeeper, its status) still shows two lines of its title,
    /// as one that says nothing does (the note took one of the title's two lines); the tiles of a row end level; and each tick stays on
    /// its number's line. Rendered to browser-tiles-note.png.
    /// DOES NOT cover: a title longer than two lines (cut with "...", whole under the pointer, by design) or the real drawings.
    /// Same-class fault it would miss: a note long enough to wrap onto a second line of its own.</summary>
    [Fact]
    public void A_thumbnail_with_a_note_still_shows_two_lines_of_its_title()
    {
        string seen = "";
        WithBrowser((window, browser) =>
        {
            browser.ThumbnailSizeSlider.Value = 140;
            browser.Rows = Lines(browser.Session, 12, ready: n => n != 2);
            browser.ShowSections(null, "");
            StandardDetailsLiveRenderTests.Pump(() => Texts(browser.ThumbnailList, "KOR-D-00002").Count > 0, TimeSpan.FromSeconds(10));
            Settle();
            Picture(window, "browser-tiles-note.png");
            var plain = Texts(browser.ThumbnailList, browser.Rows[0].Title).Single();
            var noted = Texts(browser.ThumbnailList, browser.Rows[1].Title).Single();
            double Foot(FrameworkElement of) => of.TranslatePoint(new Point(0, of.ActualHeight), browser.ThumbnailList).Y;
            double Middle(FrameworkElement of) => of.TranslatePoint(new Point(0, of.ActualHeight / 2), browser.ThumbnailList).Y;
            var tiles = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.Button>(browser.ThumbnailList).Where(x => x.IsVisible && x.DataContext is ThumbnailTile { Number: "KOR-D-00001" or "KOR-D-00002" }).ToList();
            var ticks = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.CheckBox>(browser.ThumbnailList).Where(x => x.IsVisible && x.DataContext is ThumbnailTile { Number: "KOR-D-00001" or "KOR-D-00002" }).ToList();
            var offLine = ticks.Select(t => Math.Abs(Middle(t) - Middle(Texts(browser.ThumbnailList, ((ThumbnailTile)t.DataContext).Number).Single()))).Max();
            seen = FormattableString.Invariant($"note \"{Texts(browser.ThumbnailList, "Not ready yet").Count}\"; title lines: plain {Math.Round(plain.ActualHeight / 16)}, noted {Math.Round(noted.ActualHeight / 16)}; ")
                 + FormattableString.Invariant($"tiles end {(Math.Abs(Foot(tiles[0]) - Foot(tiles[1])) < 0.5 ? "level" : "apart")}; ticks off their number's line by {(offLine <= 3 ? "nothing" : offLine.ToString("0"))}");
        }, width: 1300);
        Assert.Equal("note \"1\"; title lines: plain 2, noted 2; tiles end level; ticks off their number's line by nothing", seen);
    }

    /// <summary>Ledger row 52 (first part). Pictures that could not be read are asked for again each minute; that rebuilt the thumbnails
    /// and threw the pane back to the selected one while the person was scrolled somewhere else. The pane stays where it is.
    /// DOES NOT cover: the pictures themselves coming on the second try (DetailThumbnailsTests). Same-class fault it would miss: the
    /// pane moving when the slider changes the number of tiles in a row (meant: the selected one is shown).</summary>
    [Fact]
    public void Asking_again_for_unread_pictures_leaves_the_thumbnails_where_they_were_scrolled()
    {
        string seen = "";
        WithBrowser((window, browser) =>
        {
            browser.ThumbnailSizeSlider.Value = 140;
            browser.Rows = Lines(browser.Session, 80);
            browser.ShowSections(null, "");
            StandardDetailsLiveRenderTests.Pump(() => Texts(browser.ThumbnailList, DetailThumbnails.Unread).Count > 0, TimeSpan.FromSeconds(10));
            var scroller = StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.ScrollViewer>(browser.ThumbnailList).First();
            browser.DocumentsGrid.SelectedItem = browser.Rows[0]; // a detail is selected, at the top: the rebuilt pane went back to it
            Settle();
            scroller.ScrollToVerticalOffset(420);
            StandardDetailsLiveRenderTests.Pump(() => Texts(browser.ThumbnailList, DetailThumbnails.Unread).Count > 0 && scroller.VerticalOffset > 400, TimeSpan.FromSeconds(10));
            var before = scroller.VerticalOffset;
            browser.ForgetUnreadPictures();
            Settle(600);
            seen = FormattableString.Invariant($"scrolled {before:0} before, {StandardDetailsLiveRenderTests.Descendants<System.Windows.Controls.ScrollViewer>(browser.ThumbnailList).First().VerticalOffset:0} after");
        }, before: b => b.LoadArt = _ => Task.FromException<byte[]?>(new IOException("the share is away")));
        Assert.Equal("scrolled 420 before, 420 after", seen);
    }

    /// <summary>Ledger row 54: ReturnToSavedView had no test of its own. A detail shown on its own without the person choosing it
    /// (ShowIndividual: a double-click, a jump from a sheet) leaves Thumbnails saved; going back shows Thumbnails again and saves nothing.
    /// DOES NOT cover: the window's calls of it (Back to the sheet, a tab: the live walk).</summary>
    [Fact]
    public void Going_back_shows_the_saved_view_again_and_saves_nothing()
    {
        string seen = "";
        WithBrowser((window, browser) =>
        {
            browser.Rows = Lines(browser.Session, 4);
            browser.ShowSections(null, "");
            browser.ShowIndividual();
            seen = $"shown alone: individual {browser.IndividualSwitch.IsChecked}, saved thumbnails {browser.View.Thumbnails}, file {File.Exists(StandardDetailsView.StatePath)}";
            browser.ReturnToSavedView();
            seen += $"; back: thumbnails {browser.ThumbnailsSwitch.IsChecked}, shown {browser.ShowsThumbnails}, file {File.Exists(StandardDetailsView.StatePath)}";
            browser.IndividualSwitch.IsChecked = true; // the person's own choice is saved
            seen += $"; chosen: saved thumbnails {browser.View.Thumbnails}, file {File.Exists(StandardDetailsView.StatePath)}";
        });
        Assert.Equal("shown alone: individual True, saved thumbnails True, file False; back: thumbnails True, shown True, file False; chosen: saved thumbnails False, file True", seen);
    }

    /// <summary>Ledger row 51: the layout check's rule for a pill in a list's rows (LayoutFaults rule 5), on a grid of the test's own. A
    /// pill narrower than its word, and a pill wider than the cell it is in, are each named; a pill that fits is not.
    /// DOES NOT cover: the real lists (the walk runs the same check on the main window at every size, ComposeGuideWindowTests on the
    /// composer). Same-class fault it would miss: a pill cut by a clip that is not a layout clip (a Clip geometry set by hand).</summary>
    [Fact]
    public void The_layout_check_names_a_pill_cut_in_a_lists_row()
    {
        var faults = new List<string>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Window? window = null;
            try
            {
                System.Windows.Controls.DataGridTemplateColumn Pills(string header, double pill, double column)
                {
                    var border = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
                    border.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(11));
                    border.SetValue(System.Windows.Controls.Border.PaddingProperty, new Thickness(10, 4, 10, 4));
                    border.SetValue(FrameworkElement.WidthProperty, pill);
                    border.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                    border.SetValue(System.Windows.Controls.Border.BackgroundProperty, Brushes.Honeydew);
                    var text = new FrameworkElementFactory(typeof(System.Windows.Controls.TextBlock));
                    text.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new System.Windows.Data.Binding("."));
                    border.AppendChild(text);
                    return new System.Windows.Controls.DataGridTemplateColumn { Header = header, Width = column, CellTemplate = new DataTemplate { VisualTree = border } };
                }

                foreach (var (name, pill, column) in new[] { ("fits", 94.0, 140.0), ("narrow pill", 40.0, 140.0), ("narrow column", 94.0, 50.0) })
                {
                    var grid = new System.Windows.Controls.DataGrid { Name = "PillGrid", AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = new[] { "Approved", "Pending" } };
                    grid.Columns.Add(Pills("STATUS", pill, column));
                    grid.Columns.Add(new System.Windows.Controls.DataGridTextColumn { Header = "NEXT", Binding = new System.Windows.Data.Binding("Length"), Width = 80 });
                    window = new Window { Content = new System.Windows.Controls.Border { Child = grid }, Left = -20000, Top = -20000, Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
                    window.Show();
                    Settle();
                    faults.Add($"{name}: {string.Join("; ", LayoutFaults.Of((FrameworkElement)window.Content, new LayoutRules { CheckLists = false }).Where(x => x.StartsWith("the pill", StringComparison.Ordinal)))}"); // a bare grid's own template parts are not this test's
                    window.Close();
                    window = null;
                }
            }
            catch (Exception ex) { failure = ex; }
            finally { window?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The grids were not built within a minute.");
        Assert.True(failure is null, $"The grids failed: {failure}");
        Said("browser-pill-rule.txt", faults);
        Assert.Equal(3, faults.Count);
        Assert.Equal("fits: ", faults[0]);
        Assert.Matches("^narrow pill: the pill \"Approved\" is cut \\(its word has \\d+ of \\d+ px\\) in a row of PillGrid; the pill \"Pending\" is cut \\(its word has \\d+ of \\d+ px\\) in a row of PillGrid$", faults[1]);
        Assert.Matches("^narrow column: the pill \"Approved\" is cut by its cell \\(\\d+ of \\d+ px wide\\) in a row of PillGrid; the pill \"Pending\" is cut by its cell \\(\\d+ of \\d+ px wide\\) in a row of PillGrid$", faults[2]);
    }

    /// <summary>Ledger row 45 (and the direct test of FitActionRow row 54 asked for). Reject and Approve just shown have no width until the
    /// next layout, so the row under the drawing was fitted as if they were not there and Export to CAD stayed out, over them, until the
    /// next click or resize. Once they are laid out the row is fitted again: Export to CAD goes under "...".
    /// The window is built and never shown (no database); its content is shown in a plain window. DOES NOT cover: the widths of the real
    /// window (the live walk's Nothing_is_cut_in_a_small_window).
    /// Same-class fault it would miss: another button added to the row and shown late, which the fit does not count.</summary>
    [Fact]
    public void The_row_under_the_drawing_is_fitted_again_once_Reject_and_Approve_have_a_width()
    {
        string seen = "";
        Exception? failure = null;
        Window? host = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var theme = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute);
                if (!Application.Current!.Resources.MergedDictionaries.Any(d => d.Source == theme))
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = theme });
                const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var window = new StandardDetailsWindow(); // built, never shown: its Loaded (the database) never runs
                // Its content is shown in a plain window off the screen: a part is "visible" to WPF (IsVisible, which the fit reads) only on a screen.
                var root = (FrameworkElement)window.Content;
                window.Content = null;
                host = new Window { Content = root, Left = -20000, Top = -20000, Width = 1100, Height = 700, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
                host.Show();
                void Lay()
                {
                    root.UpdateLayout();
                    Settle(100);
                    root.UpdateLayout();
                }

                var fit = typeof(StandardDetailsWindow).GetMethod("FitActionRow", Private)!;
                window.DetailPaneColumn.Width = new GridLength(380); // a narrow pane: Open PDF, Export to CAD, Reject and Approve cannot share one row
                typeof(StandardDetailsWindow).GetField("_exportCadShown", Private)!.SetValue(window, true);
                Lay();
                fit.Invoke(window, null);
                Lay();
                seen = $"row {(window.ActionRow.ActualWidth > 0 ? "laid out" : "not laid out")}; no decide buttons: more {window.MoreActionsButton.Visibility}";
                window.RejectButton.Visibility = Visibility.Visible;
                window.ApproveButton.Visibility = Visibility.Visible;
                fit.Invoke(window, null); // as the window fits the row the moment it shows them, before any layout
                seen += $"; just shown: more {window.MoreActionsButton.Visibility}";
                Lay();
                Lay();
                seen += $"; after the layout: more {window.MoreActionsButton.Visibility}, Export to CAD {window.ExportCadButton.Visibility}";
                Said("browser-action-row.txt", new[] { seen, FormattableString.Invariant($"row {window.ActionRow.ActualWidth:0} wide, decide {window.DecideButtons.ActualWidth:0} (desired {window.DecideButtons.DesiredSize.Width:0}), Open PDF {window.OpenSheetPdfButton.Visibility} {window.OpenSheetPdfButton.Width:0}, pane {window.DetailPaneColumn.ActualWidth:0}") });
            }
            catch (Exception ex) { failure = ex; }
            finally { host?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The window was not built within a minute.");
        Assert.True(failure is null, $"The window failed: {failure}");
        Assert.Equal("row laid out; no decide buttons: more Collapsed; just shown: more Collapsed; after the layout: more Visible, Export to CAD Collapsed", seen);
    }

    private static string SourceFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return Path.Combine(dir!.FullName, "StandardDetails");
    }

    private static T RunOnDispatcher<T>(Func<Dispatcher, Task<T>> body)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var frame = new DispatcherFrame();
            dispatcher.InvokeAsync(async () =>
            {
                try { result = await body(dispatcher); }
                catch (Exception ex) { failure = ex; }
                finally { frame.Continue = false; }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The dispatcher test did not finish.");
        Assert.True(failure is null, $"The dispatcher test failed: {failure}");
        return result;
    }
}
