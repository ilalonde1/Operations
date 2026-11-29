#nullable enable
namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

// One active hot-list project as Deltek holds it: the EMPLOYEE NUMBERS of its project manager
// (PR.ProjMgr) and its drafting manager (ProjectCustomTabFields.CustDraftingManager). Either may
// be blank.
internal sealed record HotListJob(string Wbs1, string? ProjMgr, string? DraftingManager);

// One Deltek employee row: EMMain joined to EMCompany. An employee with more than one EMCompany
// row arrives as more than one of these; CompanyStatus is null when there is no EMCompany row.
internal sealed record DeltekEmployee(string Employee, string? FirstName, string? LastName, string? Email, string? CompanyStatus);

internal sealed record ReminderRecipient(string Name, string Email);

internal sealed record ReminderLeftOut(string Name, string Reason);

internal sealed record ReminderAudience(
    IReadOnlyList<ReminderRecipient> Recipients,
    IReadOnlyList<ReminderLeftOut> LeftOut,
    int HotListJobs)
{
    public IReadOnlyList<string> ToAddresses => Recipients.Select(r => r.Email).ToList();
}

// Who the Friday reminder is addressed to. Pure: no Deltek, no Graph.
//
// A PM or drafting manager is addressed only when Deltek says they are an ACTIVE employee
// (an EMCompany row with Status 'A') AND holds an email address for them (EMMain.EMail).
// Everyone else is LEFT OUT AND NAMED with the reason, never dropped silently and never
// addressed on a guess -- board row 2462 is that fault in another email (a leaver kept on a
// hard-coded list). People are matched by employee number, not by name, so two spellings of one
// name cannot split or lose a person.
internal static class WorkloadFridayReminderAudience
{
    public const string ReasonIgnored = "on the IgnoreNames knob";
    public const string ReasonNoRecord = "no employee record in Deltek (EMMain)";
    public const string ReasonNoCompanyRow = "no EMCompany row in Deltek, so not known to be active";
    public const string ReasonNoEmail = "no email address in Deltek (EMMain.EMail)";

    public static string ReasonNotActive(string status) => $"not an active employee in Deltek (EMCompany.Status '{status}')";

    public static ReminderAudience Resolve(
        IEnumerable<HotListJob> jobs,
        IEnumerable<DeltekEmployee> employees,
        IEnumerable<string> ignoreNames)
    {
        var jobList = jobs.ToList();

        var ids = jobList
            .SelectMany(j => new[] { j.ProjMgr, j.DraftingManager })
            .Select(id => (id ?? string.Empty).Trim())
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var byId = employees
            .Where(e => !string.IsNullOrWhiteSpace(e.Employee))
            .GroupBy(e => e.Employee.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var ignore = new HashSet<string>(
            ignoreNames.Select(n => n.Trim()).Where(n => n.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        // Name every person first, then walk them in name order: the To line and the left-out
        // list come out the same on every run whatever order Deltek returned its rows in.
        var people = ids
            .Select(id => (Id: id, Rows: byId.TryGetValue(id, out var rows) ? rows : null))
            .Select(p => (p.Id, p.Rows, Name: p.Rows is null ? p.Id : DisplayName(p.Id, p.Rows)))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var recipients = new List<ReminderRecipient>();
        var leftOut = new List<ReminderLeftOut>();
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (id, rows, name) in people)
        {
            if (ignore.Contains(name) || ignore.Contains(id))
            {
                leftOut.Add(new ReminderLeftOut(name, ReasonIgnored));
                continue;
            }

            if (rows is null)
            {
                leftOut.Add(new ReminderLeftOut(name, ReasonNoRecord));
                continue;
            }

            var statuses = rows
                .Select(r => (r.CompanyStatus ?? string.Empty).Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (statuses.Count == 0)
            {
                leftOut.Add(new ReminderLeftOut(name, ReasonNoCompanyRow));
                continue;
            }

            if (!statuses.Contains("A", StringComparer.OrdinalIgnoreCase))
            {
                leftOut.Add(new ReminderLeftOut(name, ReasonNotActive(string.Join("/", statuses))));
                continue;
            }

            var email = rows
                .Select(r => (r.Email ?? string.Empty).Trim())
                .FirstOrDefault(e => e.Contains('@'));

            if (email is null)
            {
                leftOut.Add(new ReminderLeftOut(name, ReasonNoEmail));
                continue;
            }

            // Two employee numbers sharing one mailbox are addressed once.
            if (seenEmails.Add(email))
                recipients.Add(new ReminderRecipient(name, email));
        }

        return new ReminderAudience(recipients, leftOut, jobList.Count);
    }

    // "First Last", or the employee number when Deltek holds no name: the display rule of
    // Kor.Operations.App FinancialsService.BuildPmDisplay.
    private static string DisplayName(string id, IReadOnlyList<DeltekEmployee> rows)
    {
        var first = rows.Select(r => (r.FirstName ?? string.Empty).Trim()).FirstOrDefault(s => s.Length > 0) ?? string.Empty;
        var last = rows.Select(r => (r.LastName ?? string.Empty).Trim()).FirstOrDefault(s => s.Length > 0) ?? string.Empty;
        var full = $"{first} {last}".Trim();
        return full.Length > 0 ? full : id;
    }
}
