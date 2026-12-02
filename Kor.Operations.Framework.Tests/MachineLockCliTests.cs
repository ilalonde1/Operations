using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>Dispatch, parser and fail-closed usage contract. Does not run the installed executable or runner scripts;
/// a stale installed kor is a same-class integration fault these in-process tests cannot detect.</summary>
public sealed class MachineLockCliTests
{
    [Fact]
    public void HelpExplainsExitsNoExpiryAndCooperatingCallers()
    {
        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(0, Cli.Program.Run(new[] { "machine", "--help" }, output, error));
        Assert.Contains("--wait-seconds", output.ToString());
        Assert.Contains("--force", output.ToString());
        Assert.Contains("no expiry", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("same-class", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4 held/not freed", output.ToString());
        Assert.Contains("local time", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Theory]
    [InlineData("free --machine KOR-302N")]
    [InlineData("free --machine KOR-302N --force --because 1234567890")]
    [InlineData("free --machine KOR-302N --purpose p --session s")]
    [InlineData("free --machine KOR-302N --purpose p --because unused")]
    [InlineData("take --machine KOR-302N --holder lane --purpose set --wait-seconds -1")]
    [InlineData("take --machine KOR-302N --holder lane --purpose set --wait-seconds nope")]
    [InlineData("take --machine KOR-302N --holder lane --purpose set --wait-seconds")]
    [InlineData("take --machine KOR-302N --holder lane --purpose")]
    [InlineData("show --machien KOR-302N")]
    [InlineData("take --machine KOR-302N --holder lane --purpose set --force")]
    [InlineData("take --machine KOR-302N --machine KOR-210 --holder lane --purpose set")]
    [InlineData("free --machine KOR-302N --purpose --force")]
    public void BadArgumentsStayExitTwoEvenWithHook(string arguments)
    {
        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(2, Cli.Program.Run(new[] { "machine" }.Concat(arguments.Split(' ')).Append("--hook").ToArray(), output, error));
        Assert.NotEmpty(output.ToString() + error);
        Assert.DoesNotContain("TAKEN:", output.ToString());
    }
}
