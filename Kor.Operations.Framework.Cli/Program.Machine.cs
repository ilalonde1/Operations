using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Machines;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// Machine CLI validation and dispatch; errors never become hook success. Does not install kor or launch runners.
/// Same-class miss: an older installed binary can still be called by a script; these verbs must be installed there.
/// </summary>
public static partial class Program
{
    private const string MachineHelp = """
        kor machine take --machine M --holder H --purpose P [--wait-seconds N]
        kor machine free --machine M (--purpose P | --session S | --force --because "20+ characters")
        kor machine show [--machine M]
        Exits: 0 taken/freed/shown; 4 held/not freed/not taken on lock contention; 2 usage/unknown machine; 1 DB error.
        Take retries every 15 seconds, up to the requested wait. Each take and its gate event commit together.
        Free requires an exact purpose or session; force records the reason and the removed holder.
        There is no expiry: a holder that dies keeps the machine until an explicit --force free.
        Times are shown in the reader's local time. Skewed host clocks affect only printed minutes; the take time comes from the DB.
        Does not stop runs started by hand or scripts that bypass take (same-class miss: an uncooperative runner).
        """;

    private static int MachineVerb(Options o, TextWriter output, BrainDb? db)
    {
        if (o.Positional.SequenceEqual(new[] { "machine", "--help" }) && o.Named.Count == 0)
        { output.WriteLine(MachineHelp); return 0; }

        MachineLockResult result;
        try
        {
            var action = o.Positional.ElementAtOrDefault(1);
            var allowed = action switch
            {
                "take" => new[] { "--machine", "--holder", "--purpose", "--wait-seconds" },
                "free" => new[] { "--machine", "--purpose", "--session", "--force", "--because" },
                "show" => new[] { "--machine" },
                _ => throw new ArgumentException("machine needs take, free or show; see kor machine --help")
            };
            if (o.Positional.Count != 2 || o.Named.Keys.Any(k => !allowed.Contains(k)) || o.Owners.Count != 0 || o.Many.Count != 0)
                throw new ArgumentException($"invalid arguments for machine {action}; see kor machine --help");

            // The shared parser keeps the last repeated option; a destructive command must not silently choose one.
            var seen = new HashSet<string>();
            for (var i = 1; i < o.Arguments.Count; i++)
            {
                var key = o.Arguments[i];
                if (!allowed.Contains(key) || !seen.Add(key)) throw new ArgumentException("unknown or repeated machine option: " + key);
                if (key != "--force")
                {
                    if (++i >= o.Arguments.Count || o.Arguments[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException(key + " needs a value");
                }
            }
            string Need(string name) => o.Get(name) ?? throw new ArgumentException(name + " is required");
            var service = new MachineLockService(new SqlMachineLockStore(db));
            var user = Environment.UserName;
            var session = BrainStore.CurrentSession() ?? "terminal:" + user;
            if (action == "take")
            {
                var wait = 0;
                if (o.Get("--wait-seconds") is { } raw && (!int.TryParse(raw, out wait) || wait < 0))
                    throw new ArgumentException("--wait-seconds must be a nonnegative integer");
                result = service.Take(Need("--machine"), Need("--holder"), Need("--purpose"), session, user, wait);
            }
            else if (action == "free")
                result = service.Free(Need("--machine"), o.Get("--purpose"), o.Get("--session"), o.Get("--force") is not null,
                    o.Get("--because"), user, session);
            else result = service.Show(o.Get("--machine"));
        }
        catch (ArgumentException e) { result = new(2, new[] { OneLine(e.Message) }); }
        foreach (var line in result.Lines) output.WriteLine(line);
        return result.Exit;
    }
}
