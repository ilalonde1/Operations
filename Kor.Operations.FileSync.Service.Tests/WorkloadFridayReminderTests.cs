#nullable enable
using Kor.Operations.FileSync.Service.ControlPlane;
using Kor.Operations.FileSync.Service.Jobs;
using Kor.Operations.FileSync.Service.Jobs.KorMapSync;
using Kor.Operations.FileSync.Service.Jobs.Shared;
using Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;
using Kor.Operations.FileSync.Service.Scheduling;
using Microsoft.Extensions.Logging.Abstractions;
using Quartz;
using Xunit;

namespace Kor.Operations.FileSync.Service.Tests;

// The Friday "update your list and Deltek" reminder (board row 8517, Jim DesRoches 29 Nov 2026).
// No network, no Deltek, no Graph: the Deltek reader and the mailer are faked behind the job's
// two small interfaces, and the control-plane store is a fake that serves knobs only.
//
// WHAT THIS COVERS:
//   - who is addressed (WorkloadFridayReminderAudience.Resolve): active employees only; a leaver
//     is left out and named; a person who is both PM and drafting manager appears once; no email,
//     no employee record and no EMCompany row are each left out and named; IgnoreNames; a stable
//     order whatever order the rows arrive in;
//   - the wording as rendered: the subject, the two numbered items, HTML-encoded;
//   - the runner end to end on fakes: Shadow (and any mode that is not exactly Live) sends
//     nothing and writes its four files; Live sends once, from Jim, to the resolved list; nobody
//     to address fails the run and sends nothing; the result message carries the counts and the
//     left-out names with reasons;
//   - the schedule: Friday 07:00 in the catalog, checked by asking Quartz for fire times;
//   - that the hot-list filter in the job's SQL is still, line for line, the one in the app's
//     FinancialsService.LoadBaseProjectsSync, and that KorMapSync's connection string did not
//     change when its helper moved to Jobs/Shared/DeltekOdbc.
//
// WHAT IT DOES NOT COVER: the two SELECTs actually running against Deltek through the KOR-APP01
// DSN (column names are taken from working code, but nothing here executes them); the Graph call
// and whether the service's app registration may send as jdesroches@ (seen only on a live send);
// the FileSync.Jobs row (db/KorTransmittals/014); the DI registration in Program.cs.
//
// A SAME-CLASS FAULT IT WOULD MISS: a wrong recipient that Deltek itself is wrong about. A PM
// who has left but whose EMCompany.Status is still 'A' is addressed, and an active PM whose
// EMMain.EMail holds an old or mistyped address is sent to that address: every test here hands
// Resolve the employee rows and believes them. The Shadow run's recipients.txt, read by a person,
// is the check for that.
public sealed class WorkloadFridayReminderTests
{
    // ---- who is addressed -------------------------------------------------------------------

    private static readonly DeltekEmployee[] Staff =
    [
        new("E0001", "Jim", "DesRoches", "jdesroches@example.test", "A"),
        new("E0002", "Conor", "Murtagh", "cmurtagh@example.test", "A"),
        new("E0003", "Pat", "Leaver", "pleaver@example.test", "T"),
        new("E0004", "Sam", "Blank", "  ", "A"),
        new("E0005", "Nora", "Norow", "nnorow@example.test", null),
        new("E0006", "Ada", "Drafting", "adrafting@example.test", "A"),
    ];

    private static ReminderAudience Resolve(IEnumerable<HotListJob> jobs, params string[] ignore)
        => WorkloadFridayReminderAudience.Resolve(jobs, Staff, ignore);

    [Fact]
    public void Active_employees_with_an_email_are_addressed_in_name_order()
    {
        var a = Resolve(
        [
            new HotListJob("31001-01", "E0001", "E0006"),
            new HotListJob("31002-01", "E0002", null),
        ]);

        Assert.Equal(
            new[] { "adrafting@example.test", "cmurtagh@example.test", "jdesroches@example.test" },
            a.ToAddresses);
        Assert.Equal(new[] { "Ada Drafting", "Conor Murtagh", "Jim DesRoches" }, a.Recipients.Select(r => r.Name));
        Assert.Empty(a.LeftOut);
        Assert.Equal(2, a.HotListJobs);
    }

    [Fact]
    public void A_leaver_is_left_out_and_named_with_the_status_deltek_holds()
    {
        var a = Resolve([new HotListJob("31001-01", "E0003", "E0002")]);

        Assert.Equal(new[] { "cmurtagh@example.test" }, a.ToAddresses);
        var left = Assert.Single(a.LeftOut);
        Assert.Equal("Pat Leaver", left.Name);
        Assert.Equal(WorkloadFridayReminderAudience.ReasonNotActive("T"), left.Reason);
        Assert.DoesNotContain("pleaver@example.test", a.ToAddresses);
    }

    [Fact]
    public void A_person_who_is_pm_and_drafting_manager_appears_once()
    {
        var a = Resolve(
        [
            new HotListJob("31001-01", "E0002", "E0002"),
            new HotListJob("31002-01", "E0001", " e0002 "),
            new HotListJob("31003-01", "E0002", ""),
        ]);

        Assert.Equal(new[] { "cmurtagh@example.test", "jdesroches@example.test" }, a.ToAddresses);
    }

    [Fact]
    public void No_email_no_record_and_no_company_row_are_each_left_out_and_named()
    {
        var a = Resolve(
        [
            new HotListJob("31001-01", "E0004", "E0005"),
            new HotListJob("31002-01", "E9999", "E0001"),
        ]);

        Assert.Equal(new[] { "jdesroches@example.test" }, a.ToAddresses);
        Assert.Equal(
            new[]
            {
                new ReminderLeftOut("E9999", WorkloadFridayReminderAudience.ReasonNoRecord),
                new ReminderLeftOut("Nora Norow", WorkloadFridayReminderAudience.ReasonNoCompanyRow),
                new ReminderLeftOut("Sam Blank", WorkloadFridayReminderAudience.ReasonNoEmail),
            },
            a.LeftOut);
    }

    [Fact]
    public void Ignore_names_are_honoured_by_name_whatever_the_case()
    {
        var a = Resolve([new HotListJob("31001-01", "E0001", "E0002")], " conor murtagh ");

        Assert.Equal(new[] { "jdesroches@example.test" }, a.ToAddresses);
        Assert.Equal(new[] { new ReminderLeftOut("Conor Murtagh", WorkloadFridayReminderAudience.ReasonIgnored) }, a.LeftOut);
    }

    [Fact]
    public void The_order_does_not_depend_on_the_order_deltek_returns_rows_in()
    {
        HotListJob[] jobs =
        [
            new("31001-01", "E0001", "E0006"),
            new("31002-01", "E0002", "E0003"),
            new("31003-01", "E0004", "E0005"),
        ];

        var forward = WorkloadFridayReminderAudience.Resolve(jobs, Staff, []);
        var backward = WorkloadFridayReminderAudience.Resolve(jobs.Reverse(), Staff.Reverse(), []);

        Assert.Equal(forward.Recipients, backward.Recipients);
        Assert.Equal(forward.LeftOut, backward.LeftOut);
        Assert.Equal(3, forward.Recipients.Count);
        Assert.Equal(3, forward.LeftOut.Count);
    }

    [Fact]
    public void Two_company_rows_one_active_is_active_and_a_shared_mailbox_is_addressed_once()
    {
        DeltekEmployee[] staff =
        [
            new("E0010", "Two", "Companies", "two@example.test", "T"),
            new("E0010", "Two", "Companies", "two@example.test", "a"),
            new("E0011", "Other", "Number", "TWO@example.test", "A"),
        ];

        var a = WorkloadFridayReminderAudience.Resolve([new HotListJob("31001-01", "E0010", "E0011")], staff, []);

        Assert.Equal(new[] { "TWO@example.test" }, a.ToAddresses);
        Assert.Empty(a.LeftOut);
    }

    // ---- the wording ------------------------------------------------------------------------

    [Fact]
    public void The_subject_and_the_two_numbered_items_are_rendered_and_encoded()
    {
        Assert.Equal("Friday reminder: update your project list and Deltek", WorkloadFridayReminderMessage.DefaultSubject);

        var html = WorkloadFridayReminderMessage.BuildHtml();

        Assert.Contains("<p>Hi all,</p>", html, StringComparison.Ordinal);
        Assert.Equal(1, Count(html, "<ol>"));
        Assert.Equal(2, Count(html, "<li "));
        Assert.Contains("<b>Your list.</b> Open KOR Operations &gt; PM Tools &gt; Workload Meeting and check your jobs", html, StringComparison.Ordinal);
        Assert.Contains("<b>Deltek.</b> For each job, the next deadline is entered in the project&#39;s Deadlines grid", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Your list.", StringComparison.Ordinal) < html.IndexOf("Deltek.</b>", StringComparison.Ordinal));
        Assert.DoesNotContain("Operations > PM", html, StringComparison.Ordinal);
        Assert.DoesNotContain("project's", html, StringComparison.Ordinal);
        Assert.Contains("<p>Thanks,<br>Jim</p>", html, StringComparison.Ordinal);
        Assert.Contains("This reminder is sent automatically every Friday at 7:00.", html, StringComparison.Ordinal);
    }

    // ---- the runner, on fakes ---------------------------------------------------------------

    private static readonly WorkloadReminderDeltekData TwoJobs = new(
        [new HotListJob("31001-01", "E0001", "E0006"), new HotListJob("31002-01", "E0002", "E0003")],
        Staff);

    [Theory]
    [InlineData("Shadow")]
    [InlineData("shadow")]
    [InlineData("SomethingElse")]
    public async Task Anything_but_live_sends_nothing_and_writes_the_shadow_files(string mode)
    {
        using var dir = new TempDir();
        var mailer = new FakeMailer();
        var runner = Runner(TwoJobs, mailer, dir.Path);

        var result = await runner.RunAsync(new JobConfig(WorkloadFridayReminderRunner.Name, mode, null, true), "Manual", null, CancellationToken.None);

        Assert.Empty(mailer.Sent);
        Assert.True(result.Success, result.Summary);
        Assert.StartsWith("Would send 1 email from jdesroches@korstructural.com to 3 recipient(s)", result.Summary, StringComparison.Ordinal);
        Assert.Contains("2 active hot-list job(s)", result.Summary, StringComparison.Ordinal);
        Assert.Contains("Left out 1: Pat Leaver (not an active employee in Deltek (EMCompany.Status 'T')).", result.Summary, StringComparison.Ordinal);

        var run = Assert.Single(Directory.GetDirectories(dir.Path));
        Assert.Equal(
            new[] { "_summary.txt", "message.html", "recipients.txt", "unaddressed.txt" },
            Directory.GetFiles(run).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(
            new[] { "Ada Drafting <adrafting@example.test>", "Conor Murtagh <cmurtagh@example.test>", "Jim DesRoches <jdesroches@example.test>" },
            File.ReadAllLines(Path.Combine(run, "recipients.txt")));
        Assert.Equal(
            new[] { "Pat Leaver - not an active employee in Deltek (EMCompany.Status 'T')" },
            File.ReadAllLines(Path.Combine(run, "unaddressed.txt")));
        Assert.Equal(WorkloadFridayReminderMessage.BuildHtml(), File.ReadAllText(Path.Combine(run, "message.html")));
        Assert.Contains("WOULD SEND", File.ReadAllText(Path.Combine(run, "_summary.txt")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Live_sends_one_email_from_jim_to_the_resolved_list()
    {
        using var dir = new TempDir();
        var mailer = new FakeMailer();
        var runner = Runner(TwoJobs, mailer, dir.Path, ("GlobalCc", "a@example.test; b@example.test"));

        var result = await runner.RunAsync(new JobConfig(WorkloadFridayReminderRunner.Name, "Live", null, true), "Cron", null, CancellationToken.None);

        var sent = Assert.Single(mailer.Sent);
        Assert.Equal("jdesroches@korstructural.com", sent.From);
        Assert.Equal(new[] { "adrafting@example.test", "cmurtagh@example.test", "jdesroches@example.test" }, sent.To);
        Assert.Equal(new[] { "a@example.test", "b@example.test" }, sent.Cc);
        Assert.Equal(WorkloadFridayReminderMessage.DefaultSubject, sent.Subject);
        Assert.Equal(WorkloadFridayReminderMessage.BuildHtml(), sent.Html);
        Assert.True(result.Success, result.Summary);
        Assert.StartsWith("Sent 1 email from jdesroches@korstructural.com to 3 recipient(s)", result.Summary, StringComparison.Ordinal);
        Assert.Contains("Left out 1: Pat Leaver", result.Summary, StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(dir.Path));
    }

    [Theory]
    [InlineData("Live")]
    [InlineData("Shadow")]
    public async Task Nobody_to_address_fails_the_run_and_sends_nothing(string mode)
    {
        using var dir = new TempDir();
        var mailer = new FakeMailer();
        var onlyALeaver = new WorkloadReminderDeltekData([new HotListJob("31001-01", "E0003", null)], Staff);
        var runner = Runner(onlyALeaver, mailer, dir.Path);

        var result = await runner.RunAsync(new JobConfig(WorkloadFridayReminderRunner.Name, mode, null, true), "Cron", null, CancellationToken.None);

        Assert.Empty(mailer.Sent);
        Assert.False(result.Success);
        Assert.StartsWith("Nobody to address: 1 active hot-list job(s)", result.Summary, StringComparison.Ordinal);
        Assert.Contains("Left out 1: Pat Leaver", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Knob_defaults_are_ians_decisions_and_the_deltek_route_kormapsync_uses()
    {
        var o = WorkloadFridayReminderOptions.FromKnobs(new Dictionary<string, string?>());
        var map = KorMapSyncOptions.FromKnobs(new Dictionary<string, string?>());

        Assert.Equal("jdesroches@korstructural.com", o.SenderAddress);
        Assert.Equal(WorkloadFridayReminderMessage.DefaultSubject, o.Subject);
        Assert.Equal(string.Empty, o.GlobalCc);
        Assert.Empty(o.IgnoreNames);
        Assert.EndsWith(Path.Combine("FileSync", "shadow", "WorkloadFridayReminder"), o.ShadowOutputDir, StringComparison.Ordinal);
        Assert.Equal(map.DeltekDsn, o.DeltekDsn);
        Assert.Equal(map.DeltekCatalog, o.DeltekCatalog);

        var set = WorkloadFridayReminderOptions.FromKnobs(new Dictionary<string, string?>
        {
            ["Subject"] = "Another subject",
            ["IgnoreNames"] = "Ada Drafting; Sam Blank,E0009",
        });
        Assert.Equal("Another subject", set.Subject);
        Assert.Equal(new[] { "Ada Drafting", "Sam Blank", "E0009" }, set.IgnoreNames);
    }

    // ---- the schedule -----------------------------------------------------------------------

    [Fact]
    public void The_catalog_fires_it_on_fridays_at_seven()
    {
        var entry = Assert.Single(FileSyncSchedulingCatalog.QuartzSchedules, s => s.RunnerType == typeof(WorkloadFridayReminderRunner));

        Assert.Equal("WorkloadFridayReminder", entry.RunnerName);
        Assert.Equal(typeof(WorkloadFridayReminderJob), entry.JobType);
        Assert.Equal("WorkloadFridayReminder-trigger", entry.TriggerName);
        Assert.Equal("0 0 7 ? * FRI", entry.CronExpression);

        // Ask Quartz, not the string: the next three fire times after Sunday 29 Nov 2026.
        var cron = new CronExpression(entry.CronExpression) { TimeZone = TimeZoneInfo.Utc };
        var at = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        var fires = new List<DateTimeOffset>();
        for (var i = 0; i < 3; i++)
        {
            at = cron.GetNextValidTimeAfter(at)!.Value;
            fires.Add(at);
        }

        Assert.Equal(
            new[]
            {
                new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 11, 7, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 18, 7, 0, 0, TimeSpan.Zero),
            },
            fires);
        Assert.All(fires, f => Assert.Equal(DayOfWeek.Friday, f.DayOfWeek));
    }

    // ---- the Deltek read: same hot list as the app, same route as KorMapSync ------------------

    [Fact]
    public void The_hot_list_filter_is_line_for_line_the_apps()
    {
        var app = File.ReadAllText(Path.Combine(RepoRoot(), "Kor.Operations.App", "Financials", "FinancialsService.cs"));
        var sql = WorkloadReminderDeltekReader.HotListSql("CAT");

        Assert.Equal(6, WorkloadReminderDeltekReader.HotListPredicates.Count);
        Assert.All(WorkloadReminderDeltekReader.HotListPredicates, p =>
        {
            Assert.Contains(p, app, StringComparison.Ordinal);
            Assert.Contains(p, sql, StringComparison.Ordinal);
        });
        Assert.Contains(WorkloadReminderDeltekReader.CustomFieldsJoin, app, StringComparison.Ordinal);
        Assert.Contains(WorkloadReminderDeltekReader.CustomFieldsJoin, sql, StringComparison.Ordinal);

        // The app's query must still read the two people from the columns this job reads.
        Assert.Contains("pr.ProjMgr", app, StringComparison.Ordinal);
        Assert.Contains("ON em2.Employee = pctf.CustDraftingManager", app, StringComparison.Ordinal);
        Assert.Contains("SELECT pr.WBS1, pr.ProjMgr, pctf.CustDraftingManager", sql, StringComparison.Ordinal);
        Assert.Contains("FROM CAT.dbo.PR pr", sql, StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN CAT.dbo.ProjectCustomTabFields pctf", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_employee_read_takes_active_from_emcompany_and_email_from_emmain()
    {
        var sql = WorkloadReminderDeltekReader.EmployeesSql("CAT");

        Assert.Contains("SELECT e.Employee, e.FirstName, e.LastName, e.EMail, ec.Status", sql, StringComparison.Ordinal);
        Assert.Contains("FROM CAT.dbo.EMMain e", sql, StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN CAT.dbo.EMCompany ec ON ec.Employee = e.Employee", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("e.Status", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_shared_deltek_route_is_the_one_kormapsync_had()
    {
        var map = KorMapSyncOptions.FromKnobs(new Dictionary<string, string?>());

        Assert.Equal("Deltek", map.DeltekDsn);
        Assert.Equal("C0000052267P_1_KOR00000000", map.DeltekCatalog);
        Assert.Equal("DSN=Deltek;UID=u;PWD=p;", map.BuildOdbcConnectionString("u", "p"));

        Assert.True(DeltekOdbc.IsSafeCatalogName(DeltekOdbc.DefaultCatalog));
        Assert.False(DeltekOdbc.IsSafeCatalogName("x; DROP TABLE PR"));
        Assert.False(DeltekOdbc.IsSafeCatalogName("a.b"));
        Assert.False(DeltekOdbc.IsSafeCatalogName(""));
        Assert.False(DeltekOdbc.IsSafeCatalogName(null));
    }

    // ---- fakes and helpers ------------------------------------------------------------------

    private static WorkloadFridayReminderRunner Runner(
        WorkloadReminderDeltekData data,
        FakeMailer mailer,
        string shadowDir,
        params (string Key, string Value)[] knobs)
    {
        var all = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["ShadowOutputDir"] = shadowDir };
        foreach (var (key, value) in knobs) all[key] = value;
        return new WorkloadFridayReminderRunner(
            new KnobsOnlyStore(all),
            new FakeDeltek(data),
            mailer,
            NullLogger<WorkloadFridayReminderRunner>.Instance);
    }

    private static int Count(string text, string piece)
    {
        var n = 0;
        for (var i = text.IndexOf(piece, StringComparison.Ordinal); i >= 0; i = text.IndexOf(piece, i + piece.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    // The checkout this test assembly was built from: the first folder above bin\ that holds the
    // app's FinancialsService.cs. One named file is read, never a scan of the tree, so copies of
    // the repo under .claude\worktrees cannot be picked up by mistake.
    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Kor.Operations.App", "Financials", "FinancialsService.cs")))
                return d.FullName;
        }

        throw new InvalidOperationException("Repo root not found above " + AppContext.BaseDirectory);
    }

    private sealed record SentMail(string From, IReadOnlyList<string> To, IReadOnlyList<string> Cc, string Subject, string Html);

    // Stands in for the service's one mail sender (Jobs/Shared/GraphMailSender). What the real
    // one puts on the wire for this job is pinned in GraphSendMailRequestTests.
    private sealed class FakeMailer : IMailSender
    {
        public List<SentMail> Sent { get; } = [];

        public Task SendAsync(OutgoingMail mail, CancellationToken ct)
        {
            Sent.Add(new SentMail(mail.From, mail.To, mail.Cc ?? [], mail.Subject, mail.Body));
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeDeltek(WorkloadReminderDeltekData data) : IWorkloadReminderDeltekReader
    {
        public Task<WorkloadReminderDeltekData> ReadAsync(WorkloadFridayReminderOptions opts, CancellationToken ct)
            => Task.FromResult(data);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("WorkloadFridayReminderTests-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { /* best-effort cleanup */ }
        }
    }

    // The runner asks the control plane for its knobs and nothing else; every other call is a
    // test fault, so it throws.
    internal sealed class KnobsOnlyStore(IReadOnlyDictionary<string, string?> knobs) : IControlPlaneStore
    {
        public Task<IReadOnlyDictionary<string, string?>> GetKnobsAsync(string jobName, CancellationToken ct)
        {
            Assert.Equal(WorkloadFridayReminderRunner.Name, jobName);
            return Task.FromResult(knobs);
        }

        public Task<bool> PingAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task WriteHeartbeatAsync(string hostName, DateTimeOffset startedAt, string mode, string? version, int jobsRegistered, int? watcherGen, CancellationToken ct) => throw new NotSupportedException();

        public Task<JobConfig?> GetJobAsync(string jobName, CancellationToken ct) => throw new NotSupportedException();

        public Task<PendingTrigger?> ClaimNextPendingTriggerAsync(string claimingHost, CancellationToken ct) => throw new NotSupportedException();

        public Task<long> RecordRunStartAsync(string jobName, string mode, string triggerSource, string? triggeredBy, string? version, CancellationToken ct) => throw new NotSupportedException();

        public Task RecordRunSuccessAsync(long runId, string summary, CancellationToken ct) => throw new NotSupportedException();

        public Task RecordRunFailureAsync(long runId, Exception ex, CancellationToken ct) => throw new NotSupportedException();

        public Task MarkTriggerCompletedAsync(long triggerId, long runId, CancellationToken ct) => throw new NotSupportedException();

        public Task MarkTriggerCancelledAsync(long triggerId, string reason, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> RecoverOwnPriorClaimsAsync(string hostName, DateTimeOffset notClaimedAfter, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> RecoverDeadHostClaimsAsync(TimeSpan heartbeatStaleAfter, CancellationToken ct) => throw new NotSupportedException();

        public Task RecordEorControlFileAsync(string periodKey, string eorFolder, string controlFileName, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, string>> GetEorControlFilesAsync(string periodKey, CancellationToken ct) => throw new NotSupportedException();
    }
}
