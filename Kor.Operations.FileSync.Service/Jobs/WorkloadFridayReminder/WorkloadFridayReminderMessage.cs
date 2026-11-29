#nullable enable
using System.Net;
using System.Text;

namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

// THE WORDING OF THE FRIDAY REMINDER. This is the one place it lives: change the text here.
// (The subject can also be overridden without a deploy by the 'Subject' knob in FileSync.JobKnobs.)
//
// Drafted by the Operations lead for board row 8517 on 29 Nov 2026, to Jim DesRoches's request:
// "every Friday morning ... a reminder email automatically sent out to remind people to update
// their list and update Deltek". Ian reviews it in a Shadow run before the job goes Live.
//
// Everything below is plain text; BuildHtml encodes it. Do not put HTML in these strings.
internal static class WorkloadFridayReminderMessage
{
    public const string DefaultSubject = "Friday reminder: update your project list and Deltek";

    public const string Greeting = "Hi all,";

    public const string Intro = "A quick Friday reminder so the workload list is right going into next week.";

    // The numbered list: a short bold lead, then the sentence.
    public static IReadOnlyList<(string Lead, string Text)> Items { get; } =
    [
        ("Your list.",
         "Open KOR Operations > PM Tools > Workload Meeting and check your jobs: priorities and notes are current, and anything finished comes off the hot list."),
        ("Deltek.",
         "For each job, the next deadline is entered in the project's Deadlines grid, finished deliverables are marked completed, and the drafting manager is filled in."),
    ];

    public const string Why = "The workload screen and the meeting report read straight from Deltek, so what is not in Deltek does not show up.";

    public const string SignOff = "Thanks,";

    public const string SignedBy = "Jim";

    public const string Footer = "This reminder is sent automatically every Friday at 7:00.";

    // Simple inline-styled HTML, the same shell as WeeklyPmDeadlinesRunner.BuildHtmlBody.
    public static string BuildHtml()
    {
        var items = new StringBuilder();
        foreach (var (lead, text) in Items)
        {
            items.Append("      <li style=\"margin-bottom:8px;\"><b>").Append(Enc(lead)).Append("</b> ").Append(Enc(text)).Append("</li>\n");
        }

        return $"""
<!DOCTYPE html>
<html>
  <body style="font-family:Arial,Helvetica,sans-serif; font-size:13px; color:#222;">
    <p>{Enc(Greeting)}</p>
    <p>{Enc(Intro)}</p>
    <ol>
{items.ToString().TrimEnd('\n')}
    </ol>
    <p>{Enc(Why)}</p>
    <p>{Enc(SignOff)}<br>{Enc(SignedBy)}</p>
    <p style="margin-top:16px; font-size:11px; color:#777;">{Enc(Footer)}</p>
  </body>
</html>
""";
    }

    private static string Enc(string s) => WebUtility.HtmlEncode(s);
}
