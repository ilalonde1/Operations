using Kor.Operations.Framework.Proof;

namespace Kor.Operations.Framework.Cli;

/// <summary>W2: <c>kor testdiff</c> - the rules, what it compares and what it does not are <see cref="TestDiff"/>'s header.</summary>
public static partial class Program
{
    private static int TestDiffVerb(Options o, TextWriter output, BrainDb? db = null)
    {
        if (o.Positional.Contains("--help"))
        {
            output.WriteLine(TestDiffHelp);
            return 0;
        }
        if (o.Get("--line") is { } baseline)
        {
            var colon = baseline.IndexOf(':');
            if (colon <= 0 || colon == baseline.Length - 1) throw new ArgumentException("--line must be R:L");
            var repo = baseline[..colon];
            var line = baseline[(colon + 1)..];
            var paths = o.Positional.Skip(1).ToArray();
            TestDiff.Result Compare(BrainDb d)
            {
                var service = new TestBaselineService(new SqlTestBaselineStore(d));
                if (o.Get("--sha") is { } sha)
                {
                    if (paths.Length != 0) throw new ArgumentException("testdiff --line --sha takes no TRX file");
                    return service.CompareCommit(repo, line, sha, NeedBaselineOption(o, "--project"));
                }
                if (paths.Length != 1) throw new ArgumentException("testdiff --line needs <new.trx> or --sha S --project P");
                return service.CompareFile(repo, line, paths[0], o.Get("--project"), o.Get("--new-sequence") ?? o.Get("--sequence"));
            }
            var comparison = db is null ? BrainDb.Read(KorStandardsConnection.Login.Brain, Compare) : Compare(db);
            foreach (var text in comparison.Lines) output.WriteLine(text);
            return comparison.Exit;
        }
        var files = o.Positional.Skip(1).ToList();
        if (files.Count != 2) throw new ArgumentException("testdiff needs <base.trx> <new.trx>");
        foreach (var f in files.Concat(new[] { o.Get("--base-sequence"), o.Get("--new-sequence") }).OfType<string>())
            if (!File.Exists(f)) throw new ArgumentException($"testdiff: no such file: {f}");
        var r = TestDiff.Compare(TestDiff.ReadTrx(files[0], o.Get("--base-sequence")), TestDiff.ReadTrx(files[1], o.Get("--new-sequence")));
        foreach (var l in r.Lines) output.WriteLine(l);
        return r.Exit;
    }
}
