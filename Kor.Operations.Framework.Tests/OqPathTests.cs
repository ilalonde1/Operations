using System.Text.Json;
using Xunit;

namespace Kor.Operations.Framework.Tests;

public sealed class OqPathTests
{
    [Fact]
    public void DryRunShowsConvertedInputAndOutputWithoutConnecting()
    {
        var script = Path.Combine(BudgetStopTests.Repo(), "tools", "SqlQuery", "oq.py");
        var text = BoardTestSupport.Python("import runpy; m=runpy.run_path(" + JsonSerializer.Serialize(script) +
            "); m['main'](['--dry-run-argv','-i','C:/x/y.sql','-o','C:/x/y.txt'])", setup: psi =>
        {
            psi.Environment["OQ_ENV"] = "OQ_TEST_CONNECTION";
            psi.Environment["OQ_TEST_CONNECTION"] = "Server=test;Database=test;User Id=test;Password=fixture-only";
        });
        Assert.Contains(@"C:\\x\\y.sql", text);
        Assert.Contains(@"C:\\x\\y.txt", text);
        Assert.Contains("password in argv: False", text);
    }

    [Theory]
    [InlineData("-i", "C:/x/y.sql", "C:\\x\\y.sql")]
    [InlineData("-i", "C:\\x\\y.sql", "C:\\x\\y.sql")]
    [InlineData("-o", "C:/x/y.txt", "C:\\x\\y.txt")]
    [InlineData("-i", "relative.sql", "relative.sql")]
    [InlineData("-i", "./x/y.sql", ".\\x\\y.sql")]
    [InlineData("-q", "SELECT 'C:/x/y.sql'", "SELECT 'C:/x/y.sql'")]
    public void SqlcmdReceivesNormalizedFileArgumentsOnly(string flag, string path, string expected)
    {
        var script = Path.Combine(BudgetStopTests.Repo(), "tools", "SqlQuery", "oq.py");
        var code = "import runpy,subprocess,json; m=runpy.run_path(" + JsonSerializer.Serialize(script) + "); " +
            "subprocess.run=lambda cmd,**kw: (print(json.dumps(cmd)) or type('R',(),{'returncode':0})()); " +
            "m['main'](" + JsonSerializer.Serialize(new[] { flag, path }) + ")";
        var text = BoardTestSupport.Python(code, setup: psi =>
        {
            psi.Environment["OQ_ENV"] = "OQ_TEST_CONNECTION";
            psi.Environment["OQ_TEST_CONNECTION"] = "Server=test;Database=test;User Id=test;Password=fixture-only";
        });
        var args = JsonSerializer.Deserialize<string[]>(text)!;
        var index = Array.IndexOf(args, flag == "-q" ? "-Q" : flag);
        Assert.True(index >= 0);
        Assert.Equal(expected, args[index + 1]);
        Assert.DoesNotContain("fixture-only", text);
    }
}
