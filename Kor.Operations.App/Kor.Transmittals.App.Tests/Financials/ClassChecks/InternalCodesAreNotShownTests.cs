#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Row 10464: finding and row numbers ("(D103)", "D41, Codex 20 Dec", "row 10365") had got into tooltips and help text.
/// COVERS: every metric definition's texts; every XAML line outside a comment; and every C# string literal outside a
/// comment, in Financials, PM Tools and the Business project. Does NOT cover: text held in a database, a code built from
/// parts at run time, or a finding letter other than D, R or E (P1-P5, P25 and Q3 are real words on these screens).
/// A same-class fault it would NOT catch: a code in a window outside those folders.
/// </summary>
public sealed class InternalCodesAreNotShownTests
{
    private static readonly Regex Code = new(@"\b[DRE]\d{1,3}\b|\bCodex\b|\b[Rr]ow \d{4,5}\b|#1\d{5}\b(?![0-9A-Fa-f])", RegexOptions.Compiled);

    // A comment, a character, or a string (verbatim, raw, plain); comments and characters are matched so a quote in one does not open a string.
    private static readonly Regex Token = new(
        "//[^\\n]*|/\\*.*?\\*/|'(?:\\\\.|[^'\\\\\\n])'|\\$*\"\"\".*?\"\"\"|(?:\\$@|@\\$|@)\"(?:\"\"|[^\"])*\"|\\$?\"(?:\\\\.|[^\"\\\\\\n])*\"",
        RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>The codes in the text a user could read: format holes ("{x:D2}"), SQL comments and colours taken out.</summary>
    private static IEnumerable<string> CodesIn(string text)
    {
        text = Regex.Replace(text, @"\{[^{}]*\}|--[^\n]*", " ");
        if (Regex.IsMatch(text.Trim('"', '$', '@'), "^#[0-9A-Fa-f]{6,8}$")) yield break;
        foreach (Match m in Code.Matches(text)) yield return m.Value;
    }

    private static IEnumerable<string> InFile(string path)
    {
        var text = File.ReadAllText(path);
        if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            text = Regex.Replace(text, "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
            text = Regex.Replace(text, "\"#[0-9A-Fa-f]{3,8}\"", "\"\"");
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                foreach (var code in CodesIn(lines[i]))
                    yield return $"{Path.GetFileName(path)}:{i + 1} {code}";
            yield break;
        }
        foreach (Match token in Token.Matches(text))
        {
            if (token.Value[0] is '/' or '\'') continue;
            foreach (var code in CodesIn(token.Value))
                yield return $"{Path.GetFileName(path)}:{text.AsSpan(0, token.Index).Count('\n') + 1} {code}";
        }
    }

    [Fact]
    public void NoVisibleText_CarriesAnInternalCode()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var files = new[] { "Kor.Operations.App/Financials", "Kor.Operations.App/PMTools", "Kor.Operations.Business" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"only {files.Count} files were read");

        var shown = files.SelectMany(InFile).ToList();
        foreach (var (key, d) in FinancialMetricDefinitions.Definitions)
            shown.AddRange(new[] { d.DisplayName, d.Description, d.Formula, d.Category }.SelectMany(CodesIn).Select(c => $"definition {key}: {c}"));

        Assert.True(shown.Count == 0, $"{shown.Count} internal codes in text a user can see: {string.Join("; ", shown)}");
    }

    [Theory]
    [InlineData("a dash means no hours (D103).", 1)]
    [InlineData("R14 applies", 1)]
    [InlineData("How it works (row 10365):", 1)]
    [InlineData("priorities P1-P5, P25 to P75, {month:D2}", 0)]
    public void TheCheck_FindsACode_AndLeavesRealWords(string text, int found) => Assert.Equal(found, CodesIn(text).Count());
}
