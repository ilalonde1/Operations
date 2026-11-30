#nullable enable
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Users.Item.SendMail;

namespace Kor.Operations.FileSync.Service.Jobs.Shared;

// THE one place this service sends mail (board row 8519). Before it, the alert notifier and six
// jobs each built their own Graph SendMail request; the seven differed in exactly the things
// OutgoingMail makes each caller state, and in nothing else. Six callers remain: the seventh,
// the WeeklyPmDeadlines job (one To, GlobalCc split, subject on one line, HTML, Sent Items),
// was deleted with its runner (board row 2445).
//
//   caller                  To    Cc              subject      body  attachment  Sent Items
//   GraphMailAlertNotifier  one   none            as given     text  -           no
//   ProjectFolderWatch      one   none            as given     text  -           no
//   MoveReportsToEor        one   GlobalCc split  on one line  text  -           no
//   MoveReportsToToSend     one   GlobalCc split  as given     text  -           no
//   ConcreteTestReports     one   GlobalCc split  on one line  HTML  one CSV     yes
//   WorkloadFridayReminder  many  GlobalCc split  on one line  HTML  -           yes
//
// (MoveReportsToToSend's subject is a constant with no line break in it; its own copy did not
// run the replace, which on that subject changes nothing.)
//
// Sends as the mailbox in From with the service's app-only token: Users[From].SendMail. One
// attempt here; whatever Graph throws comes out to the caller, and each caller keeps its own
// decision about a failed send (the alert notifier logs and swallows it, the jobs do not).
// GraphSendMailRequestTests pins the request each caller puts on the wire.
internal interface IMailSender
{
    Task SendAsync(OutgoingMail mail, CancellationToken ct);
}

// One email. Nothing here has a default except Cc and Attachments, so a caller cannot get HTML,
// a copy in Sent Items or a rewritten subject without saying so.
//
// Cc: null leaves ccRecipients out of the request; a list, even an empty one, sends it.
// SubjectOnOneLine: replace each CR and each LF in the subject with a space.
internal sealed record OutgoingMail(
    string From,
    IReadOnlyList<string> To,
    string Subject,
    string Body,
    bool BodyIsHtml,
    bool SaveToSentItems,
    bool SubjectOnOneLine,
    IReadOnlyList<string>? Cc = null,
    IReadOnlyList<MailAttachment>? Attachments = null)
{
    // "a@x; b@x, c@x" -> [a@x, b@x, c@x]; null or blank -> []. How a GlobalCc knob is read.
    public static IReadOnlyList<string> SplitAddresses(string? list)
        => string.IsNullOrWhiteSpace(list)
            ? []
            : list.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

internal sealed record MailAttachment(string Name, string ContentType, byte[] Content);

internal sealed class GraphMailSender : IMailSender
{
    private readonly GraphServiceClient _graph;

    public GraphMailSender(GraphServiceClient graph)
    {
        _graph = graph;
    }

    public async Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        var message = new Message
        {
            Subject = mail.SubjectOnOneLine
                ? mail.Subject.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)
                : mail.Subject,
            Body = new ItemBody { ContentType = mail.BodyIsHtml ? BodyType.Html : BodyType.Text, Content = mail.Body },
            ToRecipients = mail.To.Select(ToRecipient).ToList(),
        };

        if (mail.Cc is not null)
            message.CcRecipients = mail.Cc.Select(ToRecipient).ToList();

        if (mail.Attachments is not null)
        {
            message.Attachments = mail.Attachments
                .Select(a => (Attachment)new FileAttachment
                {
                    OdataType = "#microsoft.graph.fileAttachment",
                    Name = a.Name,
                    ContentType = a.ContentType,
                    ContentBytes = a.Content,
                })
                .ToList();
        }

        var requestBody = new SendMailPostRequestBody { Message = message, SaveToSentItems = mail.SaveToSentItems };

        await _graph.Users[mail.From].SendMail.PostAsync(requestBody, cancellationToken: ct).ConfigureAwait(false);
    }

    private static Recipient ToRecipient(string address)
        => new() { EmailAddress = new EmailAddress { Address = address } };
}
