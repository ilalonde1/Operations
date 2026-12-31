using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Proof;
using Kor.Operations.Framework.Records;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    private const string TestDiffHelp = """
        kor testdiff <base.trx> <new.trx> [--base-sequence Sequence.xml] [--new-sequence Sequence.xml]
        kor testdiff --line R:L <new.trx> [--project P] [--new-sequence Sequence.xml]
        kor testdiff --line R:L --sha S --project P
        Compares two TRXs by name, or a run with the live reviewed baseline in KorStandards.
        --line file mode infers P only when the TRX identifies one assembly. Commit mode selects the newest unfiltered run
        and only its current result rows; displaced rows refuse as INCOMPLETE. No filtered run stands for a full project.
        --line output is deliberately NOT a WholeGate two-file attestation. It does not compare absent tests or assertions.
        Same-class miss: a passing test that silently returns early. Exit 0 only for NO NEW FAILURES; otherwise 1.
        """;

    private const string TestRunHelp = """
        kor testrun record <file.trx> --repo R --sha S --project P [--filter F] [--sequence blame.xml] [--session ID]
        kor testrun landed --repo R --line L [--dir local-repo]
        record compares the copied TRX's SHA-256 with its source, records counts/completeness, and upserts outcomes by name.
        KOR_TEST_STORE must be a share under \\KOR-FS01\. Same-second destination collisions refuse without overwriting.
        Session comes from --session, CLAUDE_CODE_SESSION_ID, or CODEX_THREAD_ID; it is required for record.
        landed compares each unlanded run's commit with the line's current fs01 tip using merge-base --is-ancestor.
        KOR.Drafter's main and standard-details-rendered-image-store are one line: main's tip once it holds the old one's.
        It sets LandedAtUtc; it does not delete runs, fetch missing commits, or establish that tests assert enough.
        Recording does not infer --filter from a TRX. Same-class miss: a caller omits --filter for a filtered run.
        """;

    private const string BaselineHelp = """
        kor baseline add --repo R --line L --project P --test NAME --row N --reason TEXT [--session ID]
        kor baseline review <id> [--session ID]
        kor baseline retire <id> --because TEXT [--session ID]
        kor baseline list --repo R --line L
        KOR.Drafter's main and standard-details-rendered-image-store are one line: list and testdiff read the rows of both.
        Compares reported failing test names with explicitly reviewed allowances when used by testdiff --line.
        add records an UNREVIEWED allowance; review must be a different session (CK_TestBaseline_Fresh).
        retire updates RetiredAtUtc/RetiredBy/RetiredBecause; list shows live reviewed and unreviewed rows with their board row.
        Reasons and retirement explanations need at least 20 characters. Session comes from --session,
        CLAUDE_CODE_SESSION_ID, or CODEX_THREAD_ID. This does not prove the review's quality or authorize a board closure.
        Same-class miss: a caller supplies another session's ID; the table compares IDs, not the reviewer's independence.
        """;

    private static string NeedBaselineOption(Options o, string name) =>
        o.Get(name) is { Length: > 0 } value ? value : throw new ArgumentException($"{name} is required");

    private static string BaselineSession(Options o) => o.Get("--session") ?? BrainStore.CurrentSession()
        ?? Environment.GetEnvironmentVariable("CODEX_THREAD_ID")
        ?? throw new ArgumentException("--session is required outside an identified session");

    private static int TestRunVerb(Options o, TextWriter output, BrainDb? db)
    {
        if (o.Positional.Contains("--help"))
        {
            output.WriteLine(TestRunHelp);
            return 0;
        }
        var action = o.Positional.ElementAtOrDefault(1);
        if (action == "record")
        {
            // Refuse an unset/local store before opening a connection or making any filesystem write.
            var root = TestBaselineService.RequireStore(Environment.GetEnvironmentVariable("KOR_TEST_STORE"));
            if (o.Positional.Count != 3) throw new ArgumentException("testrun record needs exactly one <file.trx>");
            var repo = NeedBaselineOption(o, "--repo");
            var sha = NeedBaselineOption(o, "--sha");
            var project = NeedBaselineOption(o, "--project");
            var session = BaselineSession(o);
            var id = BrainDb.Use(db, d => new TestBaselineService(new SqlTestBaselineStore(d)).Record(
                o.Positional[2], repo, sha, project, o.Get("--filter"), o.Get("--sequence"), root, session));
            output.WriteLine($"recorded brain.TestRun {id}");
            return 0;
        }
        if (action == "landed")
        {
            if (o.Positional.Count != 2) throw new ArgumentException("testrun landed takes --repo R --line L");
            var repo = NeedBaselineOption(o, "--repo");
            var line = NeedBaselineOption(o, "--line");
            var dir = RepoLocator.Find(repo, o.Get("--dir")) ?? throw new ArgumentException($"cannot locate repo {repo}");
            var count = BrainDb.Use(db, d => new TestBaselineService(new SqlTestBaselineStore(d)).Landed(repo, line, dir));
            output.WriteLine($"landed: {count} TestRun row(s)");
            return 0;
        }
        throw new ArgumentException("testrun needs record or landed; see kor testrun --help");
    }

    private static int BaselineVerb(Options o, TextWriter output, BrainDb? db)
    {
        if (o.Positional.Contains("--help"))
        {
            output.WriteLine(BaselineHelp);
            return 0;
        }
        var action = o.Positional.ElementAtOrDefault(1);
        if (action == "list")
        {
            if (o.Positional.Count != 2) throw new ArgumentException("baseline list takes --repo R --line L");
            var repo = NeedBaselineOption(o, "--repo");
            var line = NeedBaselineOption(o, "--line");
            IReadOnlyList<string> Read(BrainDb d) => new TestBaselineService(new SqlTestBaselineStore(d)).List(repo, line);
            var rows = db is null ? BrainDb.Read(KorStandardsConnection.Login.Brain, Read) : Read(db);
            foreach (var row in rows) output.WriteLine(row);
            if (rows.Count == 0) output.WriteLine("no live baseline rows");
            return 0;
        }
        if (action == "add")
        {
            if (o.Positional.Count != 2) throw new ArgumentException("baseline add takes named options; see kor baseline --help");
            var repo = NeedBaselineOption(o, "--repo"); var line = NeedBaselineOption(o, "--line");
            var project = NeedBaselineOption(o, "--project"); var test = NeedBaselineOption(o, "--test");
            var row = o.Int("--row") ?? throw new ArgumentException("--row is required");
            var reason = NeedBaselineOption(o, "--reason"); var session = BaselineSession(o);
            var id = BrainDb.Use(db, d => new TestBaselineService(new SqlTestBaselineStore(d))
                .Add(repo, line, project, test, row, reason, session));
            output.WriteLine($"baseline {id}: unreviewed; not counted until reviewed");
            return 0;
        }
        if (action is "review" or "retire")
        {
            if (o.Positional.Count != 3 || !int.TryParse(o.Positional[2], out var id) || id <= 0)
                throw new ArgumentException($"baseline {action} needs a positive <id>");
            var session = BaselineSession(o);
            var because = action == "retire" ? NeedBaselineOption(o, "--because") : null;
            BrainDb.Use(db, d =>
            {
                var service = new TestBaselineService(new SqlTestBaselineStore(d));
                if (action == "review") service.Review(id, session);
                else service.Retire(id, session, because!);
                return 0;
            });
            output.WriteLine($"baseline {id}: {(action == "review" ? "reviewed" : "retired")}");
            return 0;
        }
        throw new ArgumentException("baseline needs add, review, retire or list; see kor baseline --help");
    }
}
