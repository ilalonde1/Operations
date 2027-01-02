using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// What a piece of Python, JavaScript, Perl or .NET text that can be seen would write (<see cref="PlanReviewGate.ShellWrites"/>): the strings its writing calls are given,
/// followed through the names they are kept in. Not run, only read: a call whose place cannot be followed counts for every string in the text.
/// DOES NOT COVER: a module of its own that writes; a path put together from parts that are no path alone. SAME-CLASS MISS: a writing call not in <see cref="Calls"/>.
/// </summary>
internal static class CodeWrites
{
    private const RegexOptions C = RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);

    // the place written stands before the call (p.write_text) or inside it (open(p, 'w'), shutil.copy(a, b))
    private static readonly Regex Calls = new(
        @"\b(?:io\.|codecs\.)?open\s*\((?<t>(?:(?!open\s*\()[^\n])*?),\s*(?:mode\s*=\s*)?[rbuf]*[""'][rbt]*[wax+][bt+]*[""']" +
        @"|\.(?:write_(?:text|bytes)|unlink|rename|touch|mkdir|rmdir|replace(?=\(\s*[^,()\n]+\))|open\(\s*(?:mode\s*=\s*)?[""'][rbt]*[wax+][bt+]*[""'])(?<=(?<t>[^\n;=:,]{1,200})\.\w+(?:\(\s*(?:mode\s*=\s*)?[""'][wax+rbt]+[""'])?)" +
        @"|\b(?:os\.(?:remove|unlink|rename|replace|makedirs|mkdir|rmdir|removedirs|link|symlink|truncate)|shutil\.\w+|(?:fs|fsp|promises)\.(?:write|append|copy|unlink|rm|rename|mkdir|createWrite|truncate|cp)\w*|(?:write|append|copy)File(?:Sync)?|createWriteStream|urlretrieve|(?:unlink|rename|rm|rmdir|mkdir|cp|copyFile|truncate)Sync|ZipFile(?=\([^\n]*[""'][wax][""'])|FileInput(?=\([^\n]*inplace)|fileinput\.input(?=\([^\n]*inplace)" +
        @"|File(?:\.|\]::)(?:Write|Append|Copy|Move|Delete|Create|Replace|Open)\w*|Directory\]::\w+|unlink|rename|StreamWriter|os\.(?:system|popen|exec\w*|spawn\w*)|subprocess\.\w+|Popen|execSync|spawnSync|execFileSync|exec|spawn|system|eval)\s*\((?<t>[^\n]{0,400})" +
        @"|\.(?:save|savefig|to_(?:csv|excel|json|markdown|html|parquet|pickle)|ez_save|extractall)\s*\((?<t>[^\n]{0,400})" +
        @"|(?<=File::Copy[\s\S]*)\b(?:copy|move|cp|mv)\s*\((?<t>[^\n]{0,400})|\bsqlite3\.connect\s*\((?=[\s\S]*(?:\bcommit\s*\(|(?i:create|insert|update|delete|drop)\s))(?<t>[^\n]{0,400})|\bopen\b[^\n;]*?[""']\s*\+?>{1,2}\s*[""']?\s*,?(?<t>[^\n;]*)", C, Rx);
    private static readonly Regex Text = new(@"(?<q>""""""|'''|[""'`])(?<s>(?:(?!\k<q>)[\s\S]){1,260}?)\k<q>", C, Rx);
    private static readonly Regex Name = new(@"(?<![\w.""'])[A-Za-z_]\w*(?![\w']|\s*\()", C, Rx);
    private static readonly HashSet<string> Known = [.. "os sys path io json str int Path pathlib shutil subprocess encoding newline utf fs process argv True False None ensure_ascii indent check capture_output text require const".Split(' ')];

    private static IEnumerable<string> Texts(string code) => Text.Matches(code).Select(m => m.Groups["s"].Value.Replace(@"\\", @"\").Trim());

    internal static bool Any(string code) => Calls.IsMatch(code);

    /// <summary>The strings that say where the code writes; none when it holds no writing call. Not followed: any string in it may be the place.</summary>
    internal static (List<string> Places, bool Followed) Places(string code, IReadOnlyList<string> args, string? file = null)
    {
        var found = new List<string>();
        var followed = new HashSet<string>();
        // what is written to a file is no place: of (path, text) the first
        foreach (var target in Calls.Matches(code).Select(m => Regex.IsMatch(m.Value, @"\A\W*(?:\w+(?:\.|\]::))*(?:write|append)(?:All|File)\w*\s*\(", C | RegexOptions.IgnoreCase, Rx) ? At(m.Groups["t"].Value, 0) ?? m.Groups["t"].Value : m.Groups["t"].Value))
            if (!Follow(target, 0)) return ([.. Texts(code), .. args], false);
        return (found, true);

        bool Follow(string expression, int depth)
        {
            var texts = Texts(expression).ToList();
            found.AddRange(texts);
            if (expression.Contains("argv") || expression.Contains("$ARGV") || expression.Contains("args")) found.AddRange(args);
            if (file is not null && (expression.Contains("__dirname") || expression.Contains("__file__"))) found.Add(file);
            var names = Name.Matches(Text.Replace(expression, "''")).Select(m => m.Value).Where(n => !Known.Contains(n)).Distinct().ToList();
            foreach (var n in names.Where(followed.Add))
            {
                var set = Regex.Matches(code, @"(?<![\w.])" + n + @"\s*(?:,\s*\w+\s*)*=(?!=)\s*(?<v>[^\n;]+)|\bfor\s+(?:\w+\s*,\s*)*" + n + @"\b[^\n]*?\bin\b(?<v>[^\n]+)|(?<![\w.])\w+\s*,\s*" + n + @"\s*=(?!=)\s*(?<v>[^\n;]+)", C, Rx);
                // handed to a function of its own: what stands in that place where it is called
                foreach (var f in Regex.Matches(code, @"\b(?:def|function)\s+(?<f>\w+)\s*\((?<a>[^)\n]*\b" + n + @"\b[^)\n]*)\)", C, Rx).ToList())
                {
                    var place = f.Groups["a"].Value.Split(',').ToList().FindIndex(a => Regex.IsMatch(a, @"\A\s*" + n + @"\b", C, Rx));
                    var calls = Regex.Matches(code, @"(?<!def |function )\b" + f.Groups["f"].Value + @"\((?<v>[^\n]*)", C, Rx).Select(c => At(c.Groups["v"].Value, place)).ToList();
                    if (calls.Count > 0 && depth < 4) return calls.All(c => c is not null && Follow(c, depth + 1));
                }
                if (set.Count == 0 && texts.Count == 0 && names.Count == 1) return false;   // handed in from elsewhere, and all there is
                if (depth < 4 && set.Any(s => !Follow(s.Groups["v"].Value, depth + 1))) return false;
            }
            return true;
        }

        static string? At(string given, int place)
        {
            var (open, from) = (0, 0);
            for (var i = 0; i <= given.Length; i++)
            {
                if (i < given.Length && given[i] is '(' or '[' or '{') open++;
                else if (i == given.Length || given[i] is ')' or ']' or '}' && open-- == 0 || given[i] == ',' && open == 0)
                {
                    if (place-- == 0) return given[from..i];
                    if (i == given.Length || given[i] != ',') return null;
                    from = i + 1;
                }
            }
            return null;
        }
    }
}
