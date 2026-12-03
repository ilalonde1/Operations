using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Jobs;

namespace Kor.Operations.Framework.Cli;

/// <summary>
/// Board row 1793: <c>kor jobs add|list|show|retire</c> over brain.Job (migration 196, <see cref="JobStore"/>). add refuses a
/// Command whose program is not an allowed C# program (IssueCheck.GateAllowlist) and an OWED job whose board row does not
/// exist (read back from oversight.Commitment through the Board login). Exits: 0 done; 2 usage or refused; 4 nothing changed
/// (no live job with that id); 1 a database error.
/// </summary>
public static partial class Program
{
    private const string JobsHelp = """
        kor jobs add --module M --name N (--command "C# verb line" | --owed-row ROW) --input machine|job|repo|file|none --owner O --description D [--memory ID] [--card ID]
        kor jobs list [--module M]
        kor jobs show --id N
        kor jobs retire --id N --because "20+ characters" [--superseded-by N]
        A job's command starts with kor, netops, takeoff or dotnet (row 1793: C#, never a script). A job whose verb is not
        built yet is added OWED with the board row that builds it. Jobs are retired, never deleted.
        """;

    /// <summary>Does this board row exist? Read through the Board login (oversight.Commitment is the board's).</summary>
    internal static Func<int, bool> BoardRowExists = row =>
        BrainDb.Read(KorStandardsConnection.Login.Board, d =>
        {
            using var c = d.Command("SELECT COUNT(*) FROM oversight.Commitment WHERE Id = @id");
            c.Parameters.AddWithValue("@id", row);
            return (int)c.ExecuteScalar()! == 1;
        });

    private static int JobsVerb(Options o, TextWriter output, BrainDb? db)
    {
        var action = o.Positional.ElementAtOrDefault(1);
        if (action is null or "--help") { output.WriteLine(JobsHelp); return action is null ? 2 : 0; }
        try
        {
            int? Int(string name) => o.Get(name) is { } v ? int.TryParse(v, out var n) && n > 0 ? n : throw new ArgumentException(name + " must be a positive number") : null;
            string Need(string name) => o.Get(name) is { Length: > 0 } v ? v : throw new ArgumentException(name + " is required; see kor jobs --help");
            switch (action)
            {
                case "add":
                {
                    var command = o.Get("--command");
                    var owed = Int("--owed-row");
                    if ((command is null) == (owed is null)) throw new ArgumentException("give --command or --owed-row, not both and not neither");
                    if (command is not null && JobStore.ProgramRefusal(command) is { } why) { output.WriteLine("refused: " + why); return 2; }
                    if (owed is { } row && !BoardRowExists(row)) { output.WriteLine($"refused: board row {row} does not exist (oversight.Commitment)"); return 2; }
                    var input = Need("--input");
                    if (!JobStore.InputKinds.Contains(input)) throw new ArgumentException("--input is one of " + string.Join("|", JobStore.InputKinds));
                    var by = JobStore.By(Environment.UserName, BrainStore.CurrentSession());
                    // --owner is collected into o.Owners by the shared parser (kor start takes several); a job has one
                    var owner = o.Owners.Count == 1 && o.Owners[0].Length > 0 ? o.Owners[0] : throw new ArgumentException("--owner is required, once");
                    var id = BrainDb.Use(db, d => JobStore.Add(d, Need("--module"), Need("--name"), command, owed, input, owner,
                        Need("--description"), Int("--memory"), Int("--card"), by));
                    var job = BrainDb.Use(db, d => JobStore.Show(d, id))!;
                    output.WriteLine("added " + JobStore.Line(job));
                    return 0;
                }
                case "list":
                {
                    var jobs = BrainDb.Use(db, d => JobStore.List(d, o.Get("--module")));
                    foreach (var j in jobs) output.WriteLine(JobStore.Line(j));
                    output.WriteLine($"{jobs.Count} live job(s){(o.Get("--module") is { } m ? " in " + m : "")}");
                    return 0;
                }
                case "show":
                {
                    var j = BrainDb.Use(db, d => JobStore.Show(d, Int("--id") ?? throw new ArgumentException("--id is required")));
                    if (j is null) { output.WriteLine("no job with that id"); return 4; }
                    output.WriteLine(JobStore.Line(j));
                    output.WriteLine($"  {j.Description}");
                    output.WriteLine($"  added by {j.CreatedBy} at {j.CreatedAt:O}" + (j.MemoryId is { } mem ? $"; record #{mem}" : "") +
                                     (j.KnowledgeCardId is { } card ? $"; netops card {card}" : ""));
                    if (j.RetiredAt is { } at) output.WriteLine($"  RETIRED {at:O} by {j.RetiredBy}: {j.RetiredBecause}" + (j.SupersededBy is { } s ? $" (superseded by #{s})" : ""));
                    return 0;
                }
                case "retire":
                {
                    var because = Need("--because");
                    if (because.Trim().Length < 20) throw new ArgumentException("--because needs 20+ characters");
                    var id = Int("--id") ?? throw new ArgumentException("--id is required");
                    // review 4602: a successor must be another job that exists and is live
                    if (Int("--superseded-by") is { } next)
                    {
                        var succ = BrainDb.Use(db, d => JobStore.Show(d, next));
                        if (next == id || succ is null || succ.RetiredAt is not null)
                        { output.WriteLine($"refused: --superseded-by {next} must be another job that exists and is not retired"); return 2; }
                    }
                    var n = BrainDb.Use(db, d => JobStore.Retire(d, id, JobStore.By(Environment.UserName, BrainStore.CurrentSession()), because, Int("--superseded-by")));
                    output.WriteLine(n == 1 ? $"retired job #{id}" : $"no live job #{id}");
                    return n == 1 ? 0 : 4;
                }
                default: throw new ArgumentException("jobs takes add, list, show or retire; see kor jobs --help");
            }
        }
        catch (ArgumentException e) { output.WriteLine("usage: " + OneLine(e.Message)); return 2; }
    }
}
