#nullable enable
using System.IO;
using System.Linq;

namespace Kor.Operations.NetworkOps.Core.Deploy;

/// <summary>One fleet deployment operation NetworkOps can run on a PC.</summary>
/// <param name="Key">Stable id; recorded in NetworkOps.Actions.Kind.</param>
/// <param name="Disruptive">Interrupts the person at the PC (closes the app/Outlook). Confirmed before a run on an active PC.</param>
/// <param name="PackageSharePath">The V&lt;N&gt;.zip the op installs; the service verifies its SHA-256 at dispatch and the
/// script pulls it from the same share. Null for ops that carry no package.</param>
public sealed record DeployOp(string Key, string Title, string Explain, bool Disruptive, int TimeoutSeconds, string? PackageSharePath = null);

/// <summary>The fleet deployment operations NetworkOps can run on a machine THROUGH ITS AGENT (as SYSTEM) -- the durable
/// delivery channel, since WinRM/RPC are blocked fleet-wide and a one-shot service is killed by the SCM timeout. Each
/// payload is an embedded <c>Deploy/*.ps1</c>; the service fans it out to the ticked machines and records each run like a
/// fix. The app's "Fleet Deploy" view (tick machines -> pick op -> run -> per-device results) is the UI, mirroring the
/// Updates view. This is how app updates and migrations reach the fleet from now on.</summary>
public static class DeployCatalog
{
    public const string MigrateToKorOps = "migrate-to-korops";

    public static readonly IReadOnlyList<DeployOp> All =
    [
        new(MigrateToKorOps, "Migrate / update to KOR Operations",
            "Puts this PC on the current KOR Operations build at C:\\KOR-Operations (add-in 1.0.0.56): migrates it off C:\\Newerforma the first time, or updates it in place after that. Re-registers the Outlook add-in to the new path, replaces stale shortcuts, removes C:\\Newerforma. Closes the app and Outlook for about a minute. V44 (2026-12-24, app 2026.12.24.3): staff grades spread twice as far from typical, office closures count as time off, and staff grades have an access list of their own. The rest is V42's, Financials and Standard Details. Financials: every finding of three audits fixed or listed, 170 of 197 figures proved against live Deltek and 27 with a stated reason, one US dollar rate a year, the staff grade's value of work counts every job since 2020; Compensation and Collections are paused. Standard Details: Compose in its own window with Find details, propose a detail or suggest a change, a Gatekeeper button for proposals, titles, retire and publish. Needs KorStandards 211 and 212 and KorTransmittals 015 to 018. App.config changed since V41: Financials and staff grades (SecurityGroup.StaffGrades.Members) open for Ian, Jim and John; the publishers are unchanged. An older app saves staff grades by an older rule, so every PC that opens Financials needs this one. Which PCs get it is the device list given when the op is run, not this package; the add-in is unchanged, so a PC already on it keeps its Outlook add-in and only the app is replaced.",
            Disruptive: true, TimeoutSeconds: 900,
            PackageSharePath: @"\\KOR-FS01\Library\11 IT\_Applications\Newerforma\New\V44.zip"),
    ];

    public static DeployOp? Get(string key) => All.FirstOrDefault(o => o.Key == key);

    /// <summary>The script that runs on the PC: the op's embedded body, with the dispatcher's values bound on top. The
    /// migrate op needs <c>$Sha</c> (its package's hash, computed by the service from the share), so the agent -- which
    /// runs a script body, not a file with arguments -- gets it as a prepended assignment.</summary>
    public static string Script(DeployOp op, string? sha)
    {
        using var s = typeof(DeployCatalog).Assembly.GetManifestResourceStream($"Deploy.{op.Key}.ps1")
            ?? throw new System.InvalidOperationException($"no embedded deploy script for {op.Key}");
        using var r = new StreamReader(s);
        var body = r.ReadToEnd();
        return sha is { Length: > 0 } ? $"$Sha = '{sha.Replace("'", "''")}'\n{body}" : body;
    }
}
