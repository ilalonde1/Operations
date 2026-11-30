#nullable enable
using System.Globalization;
using System.Text;
using Kor.Operations.FileSync.Service.ControlPlane;
using Kor.Operations.FileSync.Service.Jobs.Shared;
using Microsoft.Extensions.Logging;

namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

// Board row 8517. Jim DesRoches, 29 Nov 2026: "it would be great if every Friday morning there
// was a reminder email automatically sent out to remind people to update their list and update
// Deltek." Ian's decisions the same day: to the PMs and drafting managers who have a job on the
// Deltek hot list, Fridays 07:00, from Jim.
//
// One email, everyone in To. Built on the pattern of the other emailing runners (knobs, Shadow
// vs Live, the one mail sender) with two deliberate differences:
//   - recipients come from Deltek on every run (WorkloadFridayReminderAudience), not from the
//     hard-coded Jobs/Shared/PmDirectory, so a leaver drops off and a new PM is picked up;
//   - only Mode 'Live' sends. Anything else is treated as Shadow.
//
// Shadow writes recipients.txt, unaddressed.txt, message.html and _summary.txt under
// ShadowOutputDir\<stamp>\, logs "WOULD SEND", and sends nothing.
internal sealed class WorkloadFridayReminderRunner : IJobRunner
{
    public const string Name = "WorkloadFridayReminder";

    private readonly IControlPlaneStore _store;
    private readonly IWorkloadReminderDeltekReader _deltek;
    private readonly IMailSender _mailer;
    private readonly ILogger<WorkloadFridayReminderRunner> _logger;

    public WorkloadFridayReminderRunner(
        IControlPlaneStore store,
        IWorkloadReminderDeltekReader deltek,
        IMailSender mailer,
        ILogger<WorkloadFridayReminderRunner> logger)
    {
        _store = store;
        _deltek = deltek;
        _mailer = mailer;
        _logger = logger;
    }

    public string JobName => Name;

    public async Task<JobRunResult> RunAsync(JobConfig config, string triggerSource, string? args, CancellationToken ct)
    {
        var knobs = await _store.GetKnobsAsync(Name, ct).ConfigureAwait(false);
        var opts = WorkloadFridayReminderOptions.FromKnobs(knobs);

        var data = await _deltek.ReadAsync(opts, ct).ConfigureAwait(false);
        var audience = WorkloadFridayReminderAudience.Resolve(data.Jobs, data.Employees, opts.IgnoreNames);
        _logger.LogInformation(
            "Hot list: {Jobs} active job(s); {Addressed} to address, {LeftOut} left out.",
            audience.HotListJobs, audience.Recipients.Count, audience.LeftOut.Count);
        foreach (var p in audience.LeftOut)
            _logger.LogWarning("Not addressed: '{Name}' - {Reason}.", p.Name, p.Reason);

        var isLive = string.Equals(config.Mode, "Live", StringComparison.OrdinalIgnoreCase);
        var to = audience.ToAddresses;
        var cc = WorkloadFridayReminderOptions.SplitList(opts.GlobalCc);
        var html = WorkloadFridayReminderMessage.BuildHtml();
        var leftOutText = DescribeLeftOut(audience.LeftOut);

        string? shadowDir = null;
        if (!isLive)
        {
            var runStamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            shadowDir = Directory.CreateDirectory(Path.Combine(opts.ShadowOutputDir, runStamp)).FullName;
            WriteShadow(shadowDir, opts, audience, cc, html);
        }

        // Nobody to address is a fault, not a quiet success: on 26 Nov 2026 a report went out to
        // 0 recipients and nothing said so. Failing the run raises the service's alert.
        if (to.Count == 0)
        {
            var none = $"Nobody to address: {audience.HotListJobs} active hot-list job(s) in Deltek gave no active employee with an email. {leftOutText}"
                       + (shadowDir is null ? string.Empty : $" Shadow output: {shadowDir}");
            _logger.LogError("{Msg}", none);
            return new JobRunResult(false, none);
        }

        if (isLive)
        {
            await _mailer.SendAsync(
                new OutgoingMail(opts.SenderAddress, to, opts.Subject, html, BodyIsHtml: true, SaveToSentItems: true, SubjectOnOneLine: true, Cc: cc),
                ct).ConfigureAwait(false);
            _logger.LogInformation(
                "Sent From={From} To={To} Cc={Cc} Subj='{Subj}'.",
                opts.SenderAddress, string.Join("; ", to), string.Join("; ", cc), opts.Subject);
        }
        else
        {
            _logger.LogInformation(
                "WOULD SEND From={From} To={To} Cc={Cc} Subj='{Subj}'.",
                opts.SenderAddress, string.Join("; ", to), string.Join("; ", cc), opts.Subject);
        }

        var verb = isLive ? "Sent" : "Would send";
        return new JobRunResult(
            true,
            $"{verb} 1 email from {opts.SenderAddress} to {to.Count} recipient(s), the PMs and drafting managers of {audience.HotListJobs} active hot-list job(s). {leftOutText}"
            + (shadowDir is null ? string.Empty : $" Shadow output: {shadowDir}"));
    }

    // "Left out 2: Pat Leaver (not an active employee ...); Sam Blank (no email address ...)."
    internal static string DescribeLeftOut(IReadOnlyList<ReminderLeftOut> leftOut)
        => leftOut.Count == 0
            ? "Left out 0."
            : $"Left out {leftOut.Count}: {string.Join("; ", leftOut.Select(p => $"{p.Name} ({p.Reason})"))}.";

    private static void WriteShadow(
        string dir,
        WorkloadFridayReminderOptions opts,
        ReminderAudience audience,
        IReadOnlyList<string> cc,
        string html)
    {
        var recipients = new StringBuilder();
        foreach (var r in audience.Recipients)
            recipients.AppendLine(CultureInfo.InvariantCulture, $"{r.Name} <{r.Email}>");
        File.WriteAllText(Path.Combine(dir, "recipients.txt"), recipients.ToString(), Encoding.UTF8);

        var unaddressed = new StringBuilder();
        foreach (var p in audience.LeftOut)
            unaddressed.AppendLine(CultureInfo.InvariantCulture, $"{p.Name} - {p.Reason}");
        File.WriteAllText(Path.Combine(dir, "unaddressed.txt"), unaddressed.ToString(), Encoding.UTF8);

        File.WriteAllText(Path.Combine(dir, "message.html"), html, Encoding.UTF8);

        var summary = new StringBuilder();
        summary.AppendLine("WOULD SEND (Shadow: nothing was sent)");
        summary.AppendLine(CultureInfo.InvariantCulture, $"From:    {opts.SenderAddress}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"To:      {string.Join("; ", audience.ToAddresses)}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Cc:      {string.Join("; ", cc)}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Subject: {opts.Subject}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Active hot-list jobs read from Deltek: {audience.HotListJobs}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Addressed: {audience.Recipients.Count}   Left out: {audience.LeftOut.Count}");
        File.WriteAllText(Path.Combine(dir, "_summary.txt"), summary.ToString(), Encoding.UTF8);
    }
}
