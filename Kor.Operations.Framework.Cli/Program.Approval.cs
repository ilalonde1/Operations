using System.Globalization;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    private static int ApprovalVerb(Options o, TextWriter output, TextWriter error, BrainDb? db)
    {
        if (o.Positional.ElementAtOrDefault(1) != "find") throw new ArgumentException("approval needs find --pattern REGEX --since-hours H [--session ID]");
        var pattern = o.Get("--pattern") ?? throw new ArgumentException("approval find needs --pattern REGEX");
        if (!double.TryParse(o.Get("--since-hours"), NumberStyles.Float, CultureInfo.InvariantCulture, out var hours)
            || !double.IsFinite(hours) || hours <= 0) throw new ArgumentException("approval find needs positive --since-hours H");
        var session = o.Get("--session");
        if (session is not null && (!SessionRoles.ValidSession(session) || session == "unknown")) throw new ArgumentException("approval find: invalid --session ID");
        var now = DateTimeOffset.UtcNow;
        try
        {
            var found = ApprovalStore.Find(pattern, now.AddHours(-hours), session, db, now,
                cacheDir: o.Get("--cache-dir"), projectsDir: o.Get("--projects-dir"));
            if (found is null) { output.WriteLine("no typed approval"); return 1; }
            output.WriteLine($"brain.Event #{found.Id} {found.At:O} {found.Session}: {Clip(OneLine(found.Text), 300)}");
            return 0;
        }
        catch (Exception e) when (e is not ArgumentException)
        {
            error.WriteLine("approval find: database/ingestion error; no typed approval (" + e.GetType().Name + ")");
            return 1;
        }
    }
}
