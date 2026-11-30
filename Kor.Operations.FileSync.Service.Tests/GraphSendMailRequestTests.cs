#nullable enable
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.FileSync.Service.Alerting;
using Kor.Operations.FileSync.Service.ControlPlane;
using Kor.Operations.FileSync.Service.Jobs;
using Kor.Operations.FileSync.Service.Jobs.ConcreteTestReports;
using Kor.Operations.FileSync.Service.Jobs.MoveReportsToEor;
using Kor.Operations.FileSync.Service.Jobs.MoveReportsToToSend;
using Kor.Operations.FileSync.Service.Jobs.ProjectFolderWatch;
using Kor.Operations.FileSync.Service.Jobs.Shared;
using Kor.Operations.FileSync.Service.Jobs.WeeklyPmDeadlines;
using Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;
using Kor.Operations.FileSync.Service.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Graph;
using Microsoft.Kiota.Abstractions;
using Xunit;

namespace Kor.Operations.FileSync.Service.Tests;

// The Graph "send mail" request of each of the service's seven senders (board row 8519): the
// alert notifier and six jobs. Written BEFORE the seven private copies were folded into one
// sender, run green against the seven copies, and kept unchanged in what it asserts after the
// move: only the "the seven callers" block at the bottom (how each caller is constructed)
// may differ between the two.
//
// HOW: a real GraphServiceClient over an HttpClient whose handler records the request and
// answers 202 (or 500). So what is compared is the HTTP request the Graph SDK would put on the
// wire - method, URL and the whole JSON body, property for property, in order - not an object
// the caller built. No network, no token, no mailbox.
//
// WHAT THIS COVERS, per caller:
//   - the mailbox it sends as (the URL), To (one or many), Cc (absent, or a ';' / ',' list split
//     and trimmed, where an empty or missing list still sends "ccRecipients": []), no Bcc and no
//     other message property;
//   - the subject: CR and LF replaced by spaces for five callers, passed through untouched for
//     the alert notifier and ProjectFolderWatch;
//   - the body content type (Text or HTML) and the content, byte for byte;
//   - the attachment (ConcreteTestReports only: file name, text/csv, the file's bytes), and that
//     a missing attachment file fails before anything is sent;
//   - SaveToSentItems true or false;
//   - what happens when Graph refuses: the alert notifier swallows it, the other six let it out;
//     a cancelled token is an OperationCanceledException from all seven; the alert notifier
//     sends nothing when its from or to address is blank.
//
// WHAT IT DOES NOT COVER: anything a job does before it reaches its send - who it picks, when it
// runs, Shadow versus Live, what the body says (the bodies here are test text, except
// MoveReportsToToSend's summary and the Friday reminder, which build their own); the try/catch
// each runner has AROUND its send; the SDK's retry handler (this client has no middleware, the
// production one has the default set); the token and the app registration's right to send as a
// mailbox; the DI registrations in Program.cs.
//
// HOW FIVE OF THEM ARE REACHED: ConcreteTestReports, MoveReportsToEor, MoveReportsToToSend,
// ProjectFolderWatch and WeeklyPmDeadlines send from a private method deep inside a run that
// needs the file server, SharePoint and the control-plane database. The tests call that private
// method by name through reflection, with the runner's other dependencies null. A renamed
// method fails the test loudly ("no private method"), it does not pass.
//
// A SAME-CLASS FAULT IT WOULD MISS: a wrong ARGUMENT at a call site inside a run. If
// MoveReportsToEorRunner.RunAsync passed opts.CatchAllReportTo where the engineer's address
// belongs, or a runner passed its Cc knob as the To address, every test here stays green: they
// start at the private send method, not at RunAsync. Likewise what Exchange does with the
// request (a rejected address, a send-as refusal, a message that never arrives) is invisible -
// this captures the request, not its delivery.
public sealed class GraphSendMailRequestTests
{
    private const string From = "sender@example.test";
    private const string To = "pm@example.test";

    // ---- the request each caller puts on the wire ---------------------------------------------

    [Fact]
    public async Task Alert_notifier_sends_text_to_one_address_with_no_cc_and_does_not_save()
    {
        var graph = new FakeGraph();

        await AlertNotifier(graph, From, To).SendAlertAsync("[FileSync] job failed\r\nsecond line", "It broke.\nLine 2 <b>", CancellationToken.None);

        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request("[FileSync] job failed\r\nsecond line", "text", "It broke.\nLine 2 <b>", [To], cc: null, save: false),
            sent.Body);
    }

    [Theory]
    [InlineData("", To)]
    [InlineData("   ", To)]
    [InlineData(From, "")]
    [InlineData(From, "  ")]
    public async Task Alert_notifier_sends_nothing_when_from_or_to_is_blank(string from, string to)
    {
        var graph = new FakeGraph();

        await AlertNotifier(graph, from, to).SendAlertAsync("s", "b", CancellationToken.None);

        Assert.Empty(graph.Requests);
    }

    [Fact]
    public async Task ProjectFolderWatch_sends_text_to_one_address_with_no_cc_and_does_not_save()
    {
        var graph = new FakeGraph();

        await ProjectFolderWatch(graph, From, To, "[FileSync] 2 project folder(s)\nnot where they belong", "summary\n\nbody", CancellationToken.None);

        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request("[FileSync] 2 project folder(s)\nnot where they belong", "text", "summary\n\nbody", [To], cc: null, save: false),
            sent.Body);
    }

    [Fact]
    public async Task MoveReportsToEor_sends_text_with_a_split_cc_a_one_line_subject_and_does_not_save()
    {
        var graph = new FakeGraph();

        await MoveReportsToEor(graph, From, To, " a@example.test ; b@example.test,, c@example.test ", "Reports copied\r\nto your folder", "Hello Smith,\r\n\r\n3 reports.", CancellationToken.None);

        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request("Reports copied  to your folder", "text", "Hello Smith,\r\n\r\n3 reports.", [To], cc: ["a@example.test", "b@example.test", "c@example.test"], save: false),
            sent.Body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(" ; , ")]
    public async Task MoveReportsToEor_with_no_cc_still_sends_an_empty_cc_list(string? cc)
    {
        var graph = new FakeGraph();

        await MoveReportsToEor(graph, From, To, cc, "s", "b", CancellationToken.None);

        Assert.Equal(Request("s", "text", "b", [To], cc: [], save: false), Assert.Single(graph.Requests).Body);
    }

    [Fact]
    public async Task MoveReportsToToSend_sends_its_summary_as_text_from_the_knob_addresses_and_does_not_save()
    {
        var graph = new FakeGraph();
        var opts = MoveReportsToToSendOptions.FromKnobs(new Dictionary<string, string?>
        {
            ["SenderAddress"] = From,
            ["SummaryTo"] = "admin@example.test",
            ["GlobalCc"] = "a@example.test; b@example.test",
        });
        ToSendMoveResult[] moved = [new(default, "Smith", "31001-01 FR-01.pdf", "31001-01", @"X:\31001-01\To Send\31001-01 FR-01.pdf", null)];

        await MoveReportsToToSendSummary(
            graph, opts, moved,
            leftNotAcked: new Dictionary<string, int> { ["Jones"] = 2 },
            leftNoBatch: new Dictionary<string, int> { ["Lee"] = 1 },
            catchAllLeft: ["b.pdf", "A.pdf"],
            periodKey: "2026-11",
            CancellationToken.None);

        var nl = Environment.NewLine;
        var body =
            "Hello," + nl + nl +
            "The following files have been moved to the project server (their engineer acknowledged them):" + nl +
            @"- 31001-01 FR-01.pdf => X:\31001-01\To Send\31001-01 FR-01.pdf" + nl + nl +
            "Still waiting for the engineer to initial and delete the note (nothing moved):" + nl +
            "- Jones: 2 report(s)" + nl + nl +
            "Holding reports but were not given a note on the 1st (2026-11) -- these will not move until that engineer gets a batch, or they are initialled and moved by hand:" + nl +
            "- Lee: 1 report(s)" + nl + nl +
            "CatchAll holds 2 file(s) with no engineer. They are never moved automatically; fix EOR.csv and re-file them:" + nl +
            "- A.pdf" + nl +
            "- b.pdf" + nl + nl +
            "Thank you." + nl;
        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request("Project Reports Moved to Server", "text", body, ["admin@example.test"], cc: ["a@example.test", "b@example.test"], save: false),
            sent.Body);
    }

    [Fact]
    public async Task WeeklyPmDeadlines_sends_html_with_a_split_cc_a_one_line_subject_and_saves_to_sent_items()
    {
        var graph = new FakeGraph();

        await WeeklyPmDeadlines(graph, From, To, "a@example.test,b@example.test", "Deadlines\r\nthis week", "<p>Hi &amp; \"bye\"</p>", CancellationToken.None);

        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request("Deadlines  this week", "html", "<p>Hi &amp; \"bye\"</p>", [To], cc: ["a@example.test", "b@example.test"], save: true),
            sent.Body);
    }

    [Fact]
    public async Task WeeklyPmDeadlines_with_no_cc_still_sends_an_empty_cc_list()
    {
        var graph = new FakeGraph();

        await WeeklyPmDeadlines(graph, From, To, null, "s", "<p>b</p>", CancellationToken.None);

        Assert.Equal(Request("s", "html", "<p>b</p>", [To], cc: [], save: true), Assert.Single(graph.Requests).Body);
    }

    [Fact]
    public async Task ConcreteTestReports_sends_html_with_its_csv_attached_a_split_cc_and_saves_to_sent_items()
    {
        var graph = new FakeGraph();
        using var dir = new TempDir();
        var csv = Path.Combine(dir.Path, "2026-10 - Smith.csv");
        var bytes = Encoding.UTF8.GetBytes("Project,Count\r\n31001-01,3\r\n");
        File.WriteAllBytes(csv, bytes);

        await ConcreteTestReports(graph, From, To, "a@example.test; b@example.test", "Concrete Test Reports\n- 2026-10 - Smith", "<p>3 reports</p>", csv, CancellationToken.None);

        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request(
                "Concrete Test Reports - 2026-10 - Smith", "html", "<p>3 reports</p>", [To], cc: ["a@example.test", "b@example.test"], save: true,
                attachment: ("2026-10 - Smith.csv", "text/csv", bytes)),
            sent.Body);
    }

    [Fact]
    public async Task ConcreteTestReports_with_no_cc_still_sends_an_empty_cc_list()
    {
        var graph = new FakeGraph();
        using var dir = new TempDir();
        var csv = Path.Combine(dir.Path, "a.csv");
        File.WriteAllBytes(csv, [1, 2, 3]);

        await ConcreteTestReports(graph, From, To, null, "s", "<p>b</p>", csv, CancellationToken.None);

        Assert.Equal(
            Request("s", "html", "<p>b</p>", [To], cc: [], save: true, attachment: ("a.csv", "text/csv", [1, 2, 3])),
            Assert.Single(graph.Requests).Body);
    }

    [Fact]
    public async Task ConcreteTestReports_with_a_missing_attachment_fails_before_anything_is_sent()
    {
        var graph = new FakeGraph();
        using var dir = new TempDir();

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => ConcreteTestReports(graph, From, To, null, "s", "<p>b</p>", Path.Combine(dir.Path, "missing.csv"), CancellationToken.None));

        Assert.Empty(graph.Requests);
    }

    [Fact]
    public async Task Friday_reminder_sends_html_to_the_whole_list_with_a_split_cc_a_one_line_subject_and_saves_to_sent_items()
    {
        var graph = new FakeGraph();

        var result = await WorkloadFridayReminder(graph, CancellationToken.None,
            ("SenderAddress", From), ("GlobalCc", "a@example.test; b@example.test"), ("Subject", "Friday\r\nreminder"));

        Assert.True(result.Success, result.Summary);
        var sent = Assert.Single(graph.Requests);
        Assert.Equal(SendMailUrl(From), sent.Url);
        Assert.Equal(
            Request(
                "Friday  reminder", "html", WorkloadFridayReminderMessage.BuildHtml(),
                ["adrafting@example.test", "cmurtagh@example.test", "jdesroches@example.test"],
                cc: ["a@example.test", "b@example.test"], save: true),
            sent.Body);
    }

    [Fact]
    public async Task Friday_reminder_with_no_cc_still_sends_an_empty_cc_list()
    {
        var graph = new FakeGraph();

        await WorkloadFridayReminder(graph, CancellationToken.None, ("SenderAddress", From));

        Assert.Equal(
            Request(
                WorkloadFridayReminderMessage.DefaultSubject, "html", WorkloadFridayReminderMessage.BuildHtml(),
                ["adrafting@example.test", "cmurtagh@example.test", "jdesroches@example.test"],
                cc: [], save: true),
            Assert.Single(graph.Requests).Body);
    }

    // ---- when Graph refuses, and when the run is cancelled ------------------------------------

    [Fact]
    public async Task Alert_notifier_swallows_a_refused_send()
    {
        var graph = new FakeGraph { Status = HttpStatusCode.InternalServerError };

        await AlertNotifier(graph, From, To).SendAlertAsync("s", "b", CancellationToken.None);

        Assert.Single(graph.Requests);
    }

    [Theory]
    [MemberData(nameof(TheSixThatDoNotSwallow))]
    public async Task A_refused_send_comes_out_of_every_other_caller_as_the_graph_error(string caller)
    {
        var graph = new FakeGraph { Status = HttpStatusCode.InternalServerError };
        using var dir = new TempDir();

        await Assert.ThrowsAnyAsync<ApiException>(() => SendPlain(caller, graph, dir, CancellationToken.None));

        Assert.Single(graph.Requests);
    }

    [Theory]
    [MemberData(nameof(AllSeven))]
    public async Task A_cancelled_token_is_an_operation_cancelled_from_every_caller_and_nothing_is_sent(string caller)
    {
        var graph = new FakeGraph();
        using var dir = new TempDir();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendPlain(caller, graph, dir, cts.Token));

        Assert.Empty(graph.Requests);
    }

    public static TheoryData<string> AllSeven() =>
        ["AlertNotifier", "ConcreteTestReports", "MoveReportsToEor", "MoveReportsToToSend", "ProjectFolderWatch", "WeeklyPmDeadlines", "WorkloadFridayReminder"];

    public static TheoryData<string> TheSixThatDoNotSwallow() =>
        ["ConcreteTestReports", "MoveReportsToEor", "MoveReportsToToSend", "ProjectFolderWatch", "WeeklyPmDeadlines", "WorkloadFridayReminder"];

    // One ordinary send through the named caller.
    private static Task SendPlain(string caller, FakeGraph graph, TempDir dir, CancellationToken ct)
    {
        switch (caller)
        {
            case "AlertNotifier":
                return AlertNotifier(graph, From, To).SendAlertAsync("s", "b", ct);
            case "ConcreteTestReports":
                var csv = Path.Combine(dir.Path, "a.csv");
                File.WriteAllBytes(csv, [1, 2, 3]);
                return ConcreteTestReports(graph, From, To, null, "s", "<p>b</p>", csv, ct);
            case "MoveReportsToEor":
                return MoveReportsToEor(graph, From, To, null, "s", "b", ct);
            case "MoveReportsToToSend":
                return MoveReportsToToSendSummary(
                    graph, MoveReportsToToSendOptions.FromKnobs(new Dictionary<string, string?>()), [],
                    new Dictionary<string, int>(), new Dictionary<string, int>(), [], "2026-11", ct);
            case "ProjectFolderWatch":
                return ProjectFolderWatch(graph, From, To, "s", "b", ct);
            case "WeeklyPmDeadlines":
                return WeeklyPmDeadlines(graph, From, To, null, "s", "<p>b</p>", ct);
            case "WorkloadFridayReminder":
                return WorkloadFridayReminder(graph, ct);
            default:
                throw new ArgumentOutOfRangeException(nameof(caller), caller, "not one of the seven");
        }
    }

    // ---- what a sendMail request looks like on the wire ---------------------------------------

    private static string SendMailUrl(string from)
        => "POST https://graph.microsoft.com/v1.0/users/" + Uri.EscapeDataString(from) + "/sendMail";

    // The whole JSON body, in the order the Graph SDK writes it. cc null = no "ccRecipients"
    // property at all; cc empty = "ccRecipients": [].
    private static string Request(
        string subject, string contentType, string content, string[] to, string[]? cc, bool save,
        (string Name, string ContentType, byte[] Bytes)? attachment = null)
    {
        var message = new JsonObject { ["@odata.type"] = "#microsoft.graph.message" };
        if (attachment is { } a)
        {
            message["attachments"] = new JsonArray(new JsonObject
            {
                ["@odata.type"] = "#microsoft.graph.fileAttachment",
                ["contentType"] = a.ContentType,
                ["name"] = a.Name,
                ["contentBytes"] = Convert.ToBase64String(a.Bytes),
            });
        }

        message["body"] = new JsonObject { ["content"] = content, ["contentType"] = contentType };
        if (cc is not null) message["ccRecipients"] = Recipients(cc);
        message["subject"] = subject;
        message["toRecipients"] = Recipients(to);

        return Readable(new JsonObject { ["Message"] = message, ["SaveToSentItems"] = save });
    }

    private static JsonArray Recipients(string[] addresses)
        => new(addresses.Select(a => (JsonNode)new JsonObject { ["emailAddress"] = new JsonObject { ["address"] = a } }).ToArray());

    // Same JSON, same property order, written without \uXXXX escapes so a failure can be read.
    private static string Readable(JsonNode node)
        => node.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true });

    private sealed record SentRequest(string Url, string Body);

    // Stands where graph.microsoft.com would: records each request, answers 202 or the status set.
    private sealed class FakeGraph : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = [];

        public HttpStatusCode Status { get; init; } = HttpStatusCode.Accepted;

        public GraphServiceClient Client => new(new HttpClient(this, disposeHandler: false));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest(request.Method + " " + request.RequestUri!.AbsoluteUri, Readable(JsonNode.Parse(body)!)));

            var response = new HttpResponseMessage(Status) { RequestMessage = request };
            if ((int)Status >= 400)
                response.Content = new StringContent("{\"error\":{\"code\":\"generalException\",\"message\":\"refused by the test\"}}", Encoding.UTF8, "application/json");
            return response;
        }
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("GraphSendMailRequestTests-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { /* best-effort cleanup */ }
        }
    }

    private sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private static Task Private(object target, string method, params object?[] args)
    {
        var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{target.GetType().Name} has no private method '{method}': the send this test reaches by name has moved.");
        return (Task)m.Invoke(target, args)!;
    }

    private static readonly WorkloadReminderDeltekData TwoJobs = new(
        [new HotListJob("31001-01", "E0001", "E0006"), new HotListJob("31002-01", "E0002", null)],
        [
            new DeltekEmployee("E0001", "Jim", "DesRoches", "jdesroches@example.test", "A"),
            new DeltekEmployee("E0002", "Conor", "Murtagh", "cmurtagh@example.test", "A"),
            new DeltekEmployee("E0006", "Ada", "Drafting", "adrafting@example.test", "A"),
        ]);

    // ---- the seven callers ---------------------------------------------------------------------
    // The only block that may change when the seven copies become one sender: how each caller is
    // built. What is called on it, and everything asserted above, stays.

    private static GraphMailAlertNotifier AlertNotifier(FakeGraph graph, string from, string to)
        => new(
            new GraphMailSender(graph.Client),
            new FixedOptions<FileSyncOptions>(new FileSyncOptions { AlertFromAddress = from, AlertRecipient = to }),
            NullLogger<GraphMailAlertNotifier>.Instance);

    private static Task ConcreteTestReports(FakeGraph graph, string from, string to, string? cc, string subject, string html, string attachmentPath, CancellationToken ct)
        => Private(
            new ConcreteTestReportsRunner(null!, new GraphMailSender(graph.Client), null!, NullLogger<ConcreteTestReportsRunner>.Instance),
            "SendMailAsync", from, to, cc, subject, html, attachmentPath, ct);

    private static Task MoveReportsToEor(FakeGraph graph, string from, string to, string? cc, string subject, string body, CancellationToken ct)
        => Private(
            new MoveReportsToEorRunner(null!, null!, new GraphMailSender(graph.Client), Microsoft.Extensions.Options.Options.Create(new FileSyncOptions()), NullLogger<MoveReportsToEorRunner>.Instance),
            "SendMailAsync", from, to, cc, subject, body, ct);

    private static Task MoveReportsToToSendSummary(
        FakeGraph graph, MoveReportsToToSendOptions opts, IReadOnlyList<ToSendMoveResult> moved,
        IReadOnlyDictionary<string, int> leftNotAcked, IReadOnlyDictionary<string, int> leftNoBatch,
        IReadOnlyList<string> catchAllLeft, string periodKey, CancellationToken ct)
        => Private(
            new MoveReportsToToSendRunner(null!, null!, new GraphMailSender(graph.Client), Microsoft.Extensions.Options.Options.Create(new FileSyncOptions()), NullLogger<MoveReportsToToSendRunner>.Instance),
            "SendSummaryAsync", opts, moved, leftNotAcked, leftNoBatch, catchAllLeft, periodKey, ct);

    private static Task ProjectFolderWatch(FakeGraph graph, string from, string to, string subject, string body, CancellationToken ct)
        => Private(
            new ProjectFolderWatchRunner(null!, new GraphMailSender(graph.Client), Microsoft.Extensions.Options.Options.Create(new FileSyncOptions()), NullLogger<ProjectFolderWatchRunner>.Instance),
            "SendMailAsync", from, to, subject, body, ct);

    private static Task WeeklyPmDeadlines(FakeGraph graph, string from, string to, string? cc, string subject, string html, CancellationToken ct)
        => Private(
            new WeeklyPmDeadlinesRunner(null!, new GraphMailSender(graph.Client), NullLogger<WeeklyPmDeadlinesRunner>.Instance),
            "SendMailAsync", from, to, cc, subject, html, ct);

    // The Friday reminder has no private send: it is run whole, Live, on a faked Deltek.
    private static Task<JobRunResult> WorkloadFridayReminder(FakeGraph graph, CancellationToken ct, params (string Key, string Value)[] knobs)
    {
        var all = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in knobs) all[key] = value;
        var runner = new WorkloadFridayReminderRunner(
            new WorkloadFridayReminderTests.KnobsOnlyStore(all),
            new WorkloadFridayReminderTests.FakeDeltek(TwoJobs),
            new GraphMailSender(graph.Client),
            NullLogger<WorkloadFridayReminderRunner>.Instance);
        return runner.RunAsync(new JobConfig(WorkloadFridayReminderRunner.Name, "Live", null, true), "Cron", null, ct);
    }
}
