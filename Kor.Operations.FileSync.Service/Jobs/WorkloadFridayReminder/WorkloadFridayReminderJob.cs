#nullable enable
using Kor.Operations.FileSync.Service.ControlPlane;
using Kor.Operations.FileSync.Service.Scheduling;
using Microsoft.Extensions.Logging;
using Quartz;

namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

// Cron shim. Quartz fires this on its schedule; we look up the current job
// config (so a Shadow/Live flip in the DB takes effect on the next run) and
// hand it to JobDispatcher. Disabling Enabled=0 in FileSync.Jobs makes us
// skip without producing a JobRuns row.
[DisallowConcurrentExecution]
internal sealed class WorkloadFridayReminderJob : IJob
{
    private readonly IControlPlaneStore _store;
    private readonly JobDispatcher _dispatcher;
    private readonly ILogger<WorkloadFridayReminderJob> _logger;

    public WorkloadFridayReminderJob(
        IControlPlaneStore store,
        JobDispatcher dispatcher,
        ILogger<WorkloadFridayReminderJob> logger)
    {
        _store = store;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        var ct = context.CancellationToken;
        var config = await _store.GetJobAsync(WorkloadFridayReminderRunner.Name, ct).ConfigureAwait(false);
        if (config is null)
        {
            _logger.LogWarning("Cron fired for '{Job}' but no row exists in FileSync.Jobs.", WorkloadFridayReminderRunner.Name);
            return;
        }

        if (!config.Enabled)
        {
            _logger.LogInformation("Cron fired for '{Job}' but Enabled=0; skipping.", WorkloadFridayReminderRunner.Name);
            return;
        }

        await _dispatcher.DispatchAsync(
            config: config,
            triggerSource: "Cron",
            triggeredBy: "Quartz",
            args: null,
            triggerId: null,
            ct: ct).ConfigureAwait(false);
    }
}
