#nullable enable
using Kor.Operations.FileSync.Service.Jobs.Shared;
using Kor.Operations.FileSync.Service.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kor.Operations.FileSync.Service.Alerting;

internal sealed class GraphMailAlertNotifier : IAlertNotifier
{
    private readonly IMailSender _mail;
    private readonly IOptionsMonitor<FileSyncOptions> _options;
    private readonly ILogger<GraphMailAlertNotifier> _logger;

    public GraphMailAlertNotifier(
        IMailSender mail,
        IOptionsMonitor<FileSyncOptions> options,
        ILogger<GraphMailAlertNotifier> logger)
    {
        _mail = mail;
        _options = options;
        _logger = logger;
    }

    public async Task SendAlertAsync(string subject, string body, CancellationToken ct)
    {
        var opts = _options.CurrentValue;
        var from = opts.AlertFromAddress;
        var to = opts.AlertRecipient;

        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
        {
            _logger.LogWarning("Alert send skipped: AlertFromAddress or AlertRecipient is not configured.");
            return;
        }

        try
        {
            await _mail.SendAsync(
                new OutgoingMail(from, [to], subject, body, BodyIsHtml: false, SaveToSentItems: false, SubjectOnOneLine: false),
                ct).ConfigureAwait(false);
            _logger.LogInformation("Alert sent: {Subject} -> {Recipient}.", subject, to);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown mid-alert -- propagate so JobDispatcher's TryAlertFailureAsync
            // OCE peel can route this through the shutdown path instead of the
            // generic alert-failed path.
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Alert send failed: {Subject}.", subject);
        }
    }
}
