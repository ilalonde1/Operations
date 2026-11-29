#nullable enable
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Users.Item.SendMail;

namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

// The one thing in this job that sends. An interface so the runner's tests can prove that
// Shadow never reaches it.
internal interface IWorkloadReminderMailer
{
    Task SendAsync(string from, IReadOnlyList<string> to, IReadOnlyList<string> cc, string subject, string html, CancellationToken ct);
}

// Graph SendMail as the mailbox in 'from', the same call WeeklyPmDeadlinesRunner.SendMailAsync
// makes (app-only token, Users[from].SendMail, HTML body, saved to the sender's Sent Items).
// The difference is the To line: that one takes a single address, this one takes the list.
//
// KNOWN OVERLAP, left for the lead to rule on: this is the service's seventh private copy of
// the SendMail request (five runners and GraphMailAlertNotifier each build their own). None of
// them has a test, so folding them into one helper could not be shown to be a pure move here.
internal sealed class GraphWorkloadReminderMailer : IWorkloadReminderMailer
{
    private readonly GraphServiceClient _graph;

    public GraphWorkloadReminderMailer(GraphServiceClient graph)
    {
        _graph = graph;
    }

    public async Task SendAsync(string from, IReadOnlyList<string> to, IReadOnlyList<string> cc, string subject, string html, CancellationToken ct)
    {
        var requestBody = new SendMailPostRequestBody
        {
            Message = new Message
            {
                Subject = subject.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal),
                Body = new ItemBody { ContentType = BodyType.Html, Content = html },
                ToRecipients = to.Select(ToRecipient).ToList(),
                CcRecipients = cc.Select(ToRecipient).ToList(),
            },
            SaveToSentItems = true,
        };

        await _graph.Users[from].SendMail.PostAsync(requestBody, cancellationToken: ct).ConfigureAwait(false);
    }

    private static Recipient ToRecipient(string address)
        => new() { EmailAddress = new EmailAddress { Address = address } };
}
