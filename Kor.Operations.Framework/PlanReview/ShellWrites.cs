using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// WHAT A SHELL COMMAND WRITES, read and never run: the one place the lock (<see cref="WriteLock"/>) asks. Program text that can be seen is read by <see cref="CodeWrites"/>.
/// DOES NOT COVER: what a build, a test or a program started by Start-Process does by itself; SQL; a tool of a repo told to check, show or run (<see cref="Checking"/>).
/// SAME-CLASS MISS: a listed reader with an option that writes and is not in <see cref="Beside"/>.
/// </summary>
internal static class ShellWrites
{
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Rx = TimeSpan.FromSeconds(1);

    /// <summary>One path a call writes. For a git commit: its folder, and in <paramref name="Added"/> what the same command stages first or names
    /// in the commit itself ("*" = not known by name); <paramref name="Only"/> = it names its files, so what else is staged stays out of it.
    /// <paramref name="Sure"/>: false = it may write there, no more.</summary>
    internal sealed record Written(string Path, IReadOnlyList<string>? Added, bool Only = false, bool Sure = true);

    private static readonly Regex GitCall = new(@"\A(?i:git)(?:\s+-C\s+(?<c>""[^""]*""|'[^']*'|\S+)|\s+-c\s+(?:""[^""]*""|'[^']*'|\S+)|\s+--no-pager)*\s+(?<v>[a-z][a-z-]*)(?=\s|\z)(?<rest>[\s\S]*)\z", RegexOptions.CultureInvariant, Rx);   // -C is a folder, -c a setting
    // git commit's options that take the next word
    private static readonly Regex CommitValue = new(@"\A(?:-[A-Za-z]*[mFCct]|--(?:message|file|author|date|template|reuse-message|reedit-message|fixup|squash|trailer|cleanup))\z", RegexOptions.CultureInvariant, Rx);
    // -i among the flags, never in the program text
    private static readonly Regex SedInPlace = new(@"\A(?:-[bnErsuz]*i|--in-place(?:=|\z))", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex PerlInPlace = new(@"\A-[0-9acfglnpsStTuUvwWX]*i", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex Wrapped = new(@"\A\s*(?:\S+=\S*\s+)*(?:env|nice|sudo|time|command|exec|nohup|timeout)\s", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex Lister = new(@"\A(?:xargs(?:\s+-[InPLsda]\s*\S+|\s+-\S+)*|find\s[\s\S]*?\s-exec(?:dir)?)\s+", RegexOptions.CultureInvariant, Rx);

    /// <summary>
    /// The paths a command may write. None: a program that only reads, builds or tests (<see cref="Reads"/>, <see cref="GitReads"/>), and code that can be seen and holds nothing that writes
    /// (<see cref="CodeWrites"/>). By name: the redirects, sed -i, perl -i, tee, cp, mv, rm, PowerShell's own, git. ANY OTHER PROGRAM: what it names, and the folder it runs in unless
    /// all it names lies elsewhere. A place that cannot be read counts as that folder. Only what the shell would run: a mention in quotes, a comment and a heredoc's
    /// body are none. The folder follows each cd; a variable is read by <see cref="Named"/>.
    /// </summary>
    internal static List<Written> Of(string command, Shell shell, string? cwd, int depth = 0, string outer = "")
    {
        var found = new List<Written>();
        command = Regex.Replace(command, @"\$\(cygpath\s+-\w+\s+""?(?<p>[^"")]*)""?\)", "${p}", RegexOptions.None, Rx);   // the same path, written another way
        var whole = command;
        if (shell == Shell.Bash) command = Regex.Replace(command, @"(?<=(?:^|[\s;&|])\w+\+?=)\([^()'""$`]*\)", m => new string('_', m.Length), RegexOptions.None, Rx);   // a list of plain words runs nothing
        if (shell == Shell.Bash)
        {
            foreach (var (_, at, from, length) in Functions(command)) command = command[..at] + new string(' ', from + length + 1 - at - 1) + ':' + command[(from + length + 1)..];   // a definition runs nothing: its body is read where it is called
            command = CasePattern.Replace(command, m => m.Groups["lead"].Value + new string(' ', m.Length - m.Groups["lead"].Length));
        }
        // each $( ) is read on its own, in the folder of the piece it stands in; there it is a value not known, as long as it was
        var inside = Substitutions(command, shell);
        foreach (var (from, length) in inside) command = command[..from] + '$' + new string('_', length - 1) + command[(from + length)..];
        // a > that survives as a separator is one the shell reads; one in quotes, a comment or a heredoc is blanked (ShellText)
        var neutral = Neutral(command, '>', shell);
        var sets = Neutral(outer + whole, '=', shell);   // outer: what the command gave its variables before this part of it
        var dir = cwd;
        var was = cwd;
        var added = new List<string>();
        var outside = new Stack<string?>();   // a cd inside ( ) ends with it
        var ended = "";
        foreach (var piece in BashGuard.Pieces(command, shell))
        {
            if (ended == "(") outside.Push(dir);
            else if (ended == ")" && outside.TryPop(out var back)) dir = back;
            ended = piece.After;
            if (piece.Text.Length == 0) continue;
            var before = outer + whole[..piece.Start];
            foreach (var (from, length) in inside.Where(x => whole[x.From + 2] != '(' && depth < CommandSegments.MaxDepth && x.From >= piece.Start && x.From < piece.Start + piece.Text.Length))
                found.AddRange(Of(whole.Substring(from + 2, length - 3), shell, dir, depth + 1, before + "\n"));
            string? At(string word, string? from)
            {
                word = Named(word.Replace("$PWD", from ?? "$PWD", StringComparison.OrdinalIgnoreCase), before, sets).TrimEnd('\r');
                if (word.Length == 0 || word[0] == '$') return null;
                if (word.StartsWith("//", StringComparison.Ordinal) || word.StartsWith(@"\\", StringComparison.Ordinal)) return @"C:\";   // another PC's share: outside
                word = Regex.Replace(word, @"\$\{?\w+\}?", "_", RegexOptions.None, Rx);   // a name built at run time inside a folder that is known
                return from is null && !Regex.IsMatch(word, @"\A(?:[A-Za-z]:|[/\\~])", RegexOptions.None, Rx) ? null : CommandSegments.ResolvePath(word, from ?? "C:/", shell);
            }
            bool Names(string word) => Regex.IsMatch(word, @"[\\/.$]", RegexOptions.None, Rx) && IsPath(Named(word, before, sets), At(word, dir));
            void Add(string? path) { if ((path ?? dir) is { } at) found.Add(new Written(at, null)); }   // a place that cannot be read: the folder it runs in
            // an unknown program, or a tool given a path: it may write there, and only a look after it can say
            void Perhaps(string? path) { if ((path ?? dir) is { } at) found.Add(new Written(at, null, Sure: false)); }

            var end = piece.Start + piece.Text.Length;
            while (end > piece.Start && char.IsWhiteSpace(neutral[end - 1])) end--;   // a comment at its end is blank there
            var first = end;
            for (var i = piece.Start; i < end; i++)
            {
                if (command[i] != '>' || neutral[i] != ';') continue;
                var from = i > piece.Start && (char.IsAsciiDigit(command[i - 1]) || command[i - 1] is '&' or '*') ? i - 1 : i;
                first = Math.Min(first, from);
                var arrow = i > piece.Start && command[i - 1] is '-' or '=' or '<';
                if (i + 1 < end && command[i + 1] == '>') i++;
                if (arrow || i + 1 >= end || command[i + 1] is '=' or '(' || command[i + 1] == '&' && Regex.IsMatch(command[(i + 2)..end], @"\A\s*[\d-]", RegexOptions.None, Rx)) continue;
                var target = BashGuard.Words(command[(i + 1)..end].TrimStart('|', '&'), shell).FirstOrDefault() ?? "";
                if (target.IndexOf('<') is >= 0 and var cut) target = target[..cut];
                if (target.Length == 0 || target.StartsWith("/dev/", StringComparison.Ordinal) || target.Equals("NUL", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(target, @"\A(?:\$null|[\d.]+)\z", I, Rx)) continue;
                Add(At(target, dir));
            }

            var head = Regex.Replace(BashGuard.Head(command[piece.Start..first]), shell == Shell.PowerShell ? @"\A\$[\w:]+\s*=\s*" : @"\A(?:if|while|until|elif)\s+", "", RegexOptions.None, Rx);
            if (head.StartsWith("-v ", StringComparison.OrdinalIgnoreCase) && piece.Text.Contains("command")) continue;   // command -v x asks where x is
            if (head.StartsWith('-') && Wrapped.IsMatch(piece.Text)) head = Regex.Replace(head, @"\A(?:-\S+\s+(?:\d+\s+|\w+=\S*\s+)*)+", "", RegexOptions.None, Rx);   // env -i, nice -n 5
            if (CommandSegments.ChangeDir.Match(head) is { Success: true } cd)
            {
                (dir, was) = (BashGuard.Words(cd.Groups["d"].Value, shell).FirstOrDefault(w => w != "--") is { } to ? to == "-" ? was : At(to, dir) ?? dir : dir, dir);
                continue;
            }
            if (head is "popd" or "Pop-Location") { dir = was; continue; }
            var run = BashGuard.Words(Lister.Replace(head, ""), shell);
            if (depth < CommandSegments.MaxDepth && run.Count > 1 && BashGuard.Program(run[0]) is var sub && sub is "bash" or "sh" or "zsh" or "pwsh" or "powershell" or "cmd")
            {
                var k = run.FindIndex(w => Regex.IsMatch(w, sub == "cmd" ? @"\A/{1,2}[ck]\z" : @"\A-(?:\w*c|Command|enc|EncodedCommand)\z", I, Rx));
                // powershell "Set-Content a b" has no -Command
                var inner = k >= 0 && k + 1 < run.Count ? sub == "cmd" ? string.Join(' ', run.Skip(k + 1)) : run[k].StartsWith("-e", StringComparison.OrdinalIgnoreCase) && sub.StartsWith('p') ? CommandSegments.InnerCommand(run[k + 1], "-enc", sub) : run[k + 1]
                    : sub.StartsWith('p') ? run.Skip(1).FirstOrDefault(w => !w.StartsWith('-') && w.Contains(' ') && !w.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) : null;
                if (inner is not null)
                {
                    found.AddRange(Of(inner, CommandSegments.ShellOf(sub), dir, depth + 1, before + "\n"));
                    continue;
                }
            }
            var listed = Lister.Match(head);
            if (GitCall.Match(head[(listed.Success ? listed.Length : 0)..]) is { Success: true } git)
            {
                var at = git.Groups["c"].Success ? At(BashGuard.Words(git.Groups["c"].Value, shell).FirstOrDefault() ?? "", dir) : dir;
                var rest = Bare(BashGuard.Words(git.Groups["rest"].Value, shell));
                // $FILES holding several names is several words
                IEnumerable<string> Paths(IEnumerable<string> named) => named.SelectMany(w => w[0] == '$' && !Path.Exists(At(w, at)) ? Named(w, before, sets).Split(' ', StringSplitOptions.RemoveEmptyEntries) : [w])
                    .Select(w => w == "." ? "*" : At(w, at) ?? "*");
                switch (git.Groups["v"].Value.ToLowerInvariant())
                {
                    case "add" or "rm" or "mv":
                    {
                        var named = rest.Where(w => !w.StartsWith('-')).ToList();
                        added.AddRange(listed.Success || named.Count == 0 || rest.Any(w => w is "-A" or "-u" or "--all" or "--update" || w.StartsWith("--pathspec", StringComparison.Ordinal)) ? ["*"] : Paths(named));
                        if (!git.Groups["v"].Value.Equals("add", StringComparison.OrdinalIgnoreCase) && !rest.Contains("--cached")) Add(at);
                        break;
                    }
                    case "archive" when !rest.Any(w => w is "-o" || w.StartsWith("--output", StringComparison.Ordinal)): break;   // to the screen or the next program
                    case "checkout" or "restore" when (!rest.Contains("--staged") || rest.Contains("--worktree")) && rest.SkipWhile(w => w != "--").Skip(1).ToList() is { Count: > 0 } put: put.ForEach(w => Add(At(w, at))); break;
                    case "symbolic-ref" when rest.Count(w => !w.StartsWith('-')) < 2 && !rest.Any(w => w is "-d" or "--delete"): break;
                    case "worktree" when rest.ElementAtOrDefault(0) is "add" or "move": Add(At(rest.Skip(1).Where((w, k) => !w.StartsWith('-') && !(rest[k] is "-b" or "-B" or "--reason")).ElementAtOrDefault(rest[0] == "add" ? 0 : 1) ?? "", at)); break;
                    case "bundle" when rest.ElementAtOrDefault(0) == "create": Add(At(rest.Skip(1).FirstOrDefault(w => !w.StartsWith('-')) ?? "", at)); break;
                    case "stash" when rest.Any(w => w is "list" or "show"): break;
                    case "reset" when !rest.Contains("--hard"): added.Add("*"); break;   // what is staged after it is not known before
                    case "apply" when !rest.Any(w => w is "--check" or "--stat" or "--numstat" or "--summary" or "--cached" or "--help" or "-h"): Add(at); break;
                    case "apply": break;
                    case "commit" when at is not null && !rest.Any(w => w is "--dry-run" or "--help" or "-h"):
                        var files = rest.Where((w, k) => !w.StartsWith('-') && !(k > 0 && CommitValue.IsMatch(rest[k - 1]) && !rest.Take(k - 1).Contains("--"))).ToList();
                        var all = rest.TakeWhile(w => w != "--").Any(w => w is "--all" || w.StartsWith("--pathspec", StringComparison.Ordinal) || Regex.IsMatch(w, @"\A-[b-ln-z]*a[a-z]*\z", RegexOptions.None, Rx));
                        found.Add(all ? new Written(at, ["*"]) : files.Count == 0 ? new Written(at, added.ToArray())
                            : new Written(at, Paths(files).Concat(rest.Any(w => w is "-i" or "--include") ? added : []).ToArray(), !rest.Any(w => w is "-i" or "--include")));
                        break;
                    case "commit": break;
                    case var v when rest.Any(w => w is "--help" or "-h" or "--dry-run") || v == "restore" && rest.Contains("--staged") && !rest.Contains("--worktree"): break;
                    case var v when GitReads.IsMatch(v):
                        if ((Value(rest, @"\A--output\z") ?? rest.FirstOrDefault(w => w.StartsWith("--output=", StringComparison.Ordinal))?[9..]) is { } made) Add(At(made, at));
                        break;
                    default: Add(at); break;
                }
                continue;
            }

            head = head[(listed.Success ? listed.Length : 0)..];
            var words = BashGuard.Words(head, shell);
            // Q="python x.py -q"; $Q "..."
            if (words.Count > 0 && words[0].StartsWith('$') && Named(words[0], before, sets) is var held && held.Contains(' ') && !File.Exists(held)) words = [.. BashGuard.Words(held, shell), .. words.Skip(1)];
            if (words.Count == 0 || NoProgram(piece.Text, head, words, before, shell)) continue;
            var program = BashGuard.Program(Named(words[0], before, sets));
            var args = words.Skip(1).SelectMany(w => w.StartsWith("--", StringComparison.Ordinal) && w.IndexOf('=') is > 2 and var eq ? new[] { w[..eq], w[(eq + 1)..] } : [w]).ToList();
            if (program.Contains('-') && args.Contains("-WhatIf", StringComparer.OrdinalIgnoreCase)) continue;
            if (program is "new-item" or "ni" && Value(args, @"\A-(?:ItemType|Type)\z") is { } kind && kind.Equals("Directory", StringComparison.OrdinalIgnoreCase)) continue;   // an empty folder is no file
            if (program.StartsWith("py", StringComparison.Ordinal) && Value(args, @"\A-m\z") is { } tool) (program, args) = (tool, args.Skip(args.IndexOf(tool) + 1).ToList());   // python -m black x
            var plain = args.Where(w => !w.StartsWith('-') && w is not ("{}" or ";" or "+")).ToList();
            if (program == "trap" && depth < CommandSegments.MaxDepth && plain.Count > 0) { found.AddRange(Of(plain[0], shell, dir, depth + 1, before + "\n")); continue; }
            if (Beside(program, args, plain) is { Count: > 0 } beside)
            {
                beside.ForEach(w => Add(w is null ? null : At(w, dir)));
                if (!Scripted.IsMatch(program)) continue;   // what its code writes is read too
            }
            switch (program)
            {
                case "sed" or "perl" when args.Any(w => (program == "sed" ? SedInPlace : PerlInPlace).IsMatch(w)):
                {
                    // the program text: after each flag that ends in e (or sed's f), else sed's first plain word
                    var files = args.Where((w, k) => !w.StartsWith('-') && !(k > 0 && Regex.IsMatch(args[k - 1], program == "sed" ? @"\A-\w*[ef]\z" : @"\A-(?![MmI])\w*[eE]\z", RegexOptions.None, Rx))).ToList();
                    if (program == "sed" && !args.Any(w => Regex.IsMatch(w, @"\A-\w*[ef]\z", RegexOptions.None, Rx))) files = files.Skip(1).ToList();
                    var paths = files.Where(w => w is not ("{}" or ";" or "+")).Select(w => At(w, dir)).ToList();
                    if (paths.Count == 0) Add(null);   // xargs or find hands it the files
                    paths.ForEach(Add);
                    break;
                }
                case "ffmpeg" when args.Count > 0:
                    // PowerShell's ($o -replace 'png','jpg') as its last word: beside $o
                    if (piece.After == "(") Add(At(BashGuard.Words(whole[Math.Min(whole.Length, piece.Start + piece.Text.Length + 1)..], shell).FirstOrDefault() ?? "", dir));
                    else if (args[^1] != "-") Add(At(args[^1], dir));
                    break;
                case "pdftotext" or "pdftoppm" when args.Count > 0 && args[^1] == "-": break;   // to the screen
                case "find" when args.Contains("-delete"): Add(At(plain.FirstOrDefault() ?? ".", dir)); break;
                case "tee": plain.ForEach(w => Add(At(w, dir))); break;
                case "cp" or "mv" or "copy-item" or "move-item" or "pdftotext" or "pdftoppm":
                {
                    if (program.StartsWith("pdf", StringComparison.Ordinal)) plain = plain.Where(w => !Regex.IsMatch(w, @"\A\d+\z", RegexOptions.None, Rx)).ToList();
                    var into = Value(args, program is "cp" or "mv" ? @"\A(?:-t|--target-directory)\z" : @"\A-Dest\w*\z");
                    var sources = program is "cp" or "mv" ? plain : Value(args, @"\A-(?:Path|LiteralPath)\z") is { } p ? new List<string> { p }.Concat(plain.Where(w => w != p)).ToList() : plain;
                    if (into is null && (sources.Count > 1 || listed.Success && sources.Count == 1 || sources is [var one] && one.Contains('{'))) into = sources[^1];
                    if (into is null && program is "move-item" or "copy-item") Add(null);
                    sources = sources.Where(w => w != into).ToList();
                    if (program is "mv" or "move-item") sources.ForEach(w => Add(At(w, dir)));
                    if (into is null or "-") break;
                    if (At(into, dir) is not { } dest) { Add(null); break; }
                    if (!into.EndsWith('/') && !into.EndsWith('\\') && !Directory.Exists(dest)) Add(dest);
                    else if (sources.Count == 0) Add(dest);
                    else foreach (var s in sources) Add(Path.Combine(dest, Regex.Replace(s.TrimEnd('/', '\\'), @"\A.*[/\\]|[""<>|:*?$]", "", RegexOptions.Singleline, Rx)));
                    break;
                }
                case "set-content" or "add-content" or "out-file" or "tee-object" or "export-csv" or "export-clixml":
                    Add(At(Value(args, @"\A-(?:Path|LiteralPath|FilePath)\z") ?? args.Where((w, k) => !w.StartsWith('-') && !(k > 0 && Regex.IsMatch(args[k - 1], @"\A-(?:Encoding|Value|Width|InputObject|Stream|Variable|Delimiter)\z", I, Rx))).FirstOrDefault() ?? "", dir));
                    break;
                default:
                {
                    if (args.Any(w => w is "--help" or "--version") || Reads.IsMatch(program + " " + string.Join(' ', args) + " ")) break;
                    // a module, a function or a wrapper that runs another
                    if (!Scripted.IsMatch(program) && !Makes.IsMatch(program) && args.FindIndex(w => BashGuard.Program(w) is "python" or "python3" or "py" or "node" or "perl" or "bash" or "sh" or "pwsh") is >= 0 and var runs) (program, args) = (BashGuard.Program(args[runs]), args.Skip(runs + 1).ToList());
                    if (program.StartsWith("py", StringComparison.Ordinal) && Value(args, @"\A-m\z") is { } module)   // uv run python -m black x
                        (program, args) = (module, args.Skip(args.IndexOf(module) + 1).ToList());
                    if (Reads.IsMatch(program + " " + string.Join(' ', args) + " ")) break;
                    if (program == "claude" && args.IndexOf("--tools") is >= 0 and var with && !args.Skip(with + 1).TakeWhile(w => !w.StartsWith("--", StringComparison.Ordinal)).Any(w => Regex.IsMatch(w, @"Bash|PowerShell|Edit|Write|default", I, Rx))) break;
                    if (program == "claude" && args.FindIndex(w => w.Equals("--disallowedTools", StringComparison.OrdinalIgnoreCase)) is >= 0 and var not && args.Skip(not + 1).Any(w => w.Contains("Edit")) && args.Skip(not + 1).Any(w => w.Contains("Bash"))) break;
                    if (program == "codex")
                    {
                        if (args.Any(w => w is "workspace-write" or "danger-full-access" or "--full-auto" or "apply" || w.StartsWith("--dangerously", StringComparison.Ordinal))) Add(Value(args, @"\A(?:(?-i:-C)|--cd)\z") is { } of ? At(of, dir) : dir);
                        break;
                    }
                    // a function the command gives itself, with what it is handed in its place
                    if (depth < CommandSegments.MaxDepth && shell == Shell.Bash && (outer + whole) is var text && Functions(text).LastOrDefault(f => f.Name == words[0]) is { Name: not null } own)
                    {
                        found.AddRange(Of(Handed(text.Substring(own.From, own.Length), args), shell, dir, depth + 1, before + "\n"));
                        break;
                    }
                    args = args.Where((w, k) => k == 0 || !Regex.IsMatch(args[k - 1], @"\A(?:-i|--input|-Html|-Source|-Src|--from|-ItemType|-Type|-ErrorAction|-EA|-Value|-Filter|-NewName|-WindowTitle|--filter)\z", I, Rx)).ToList();
                    var named = args.Select(w => w.StartsWith('-') ? w[(w.IndexOf('=') + 1)..] : w).Where(w => !w.StartsWith('-')).ToList();
                    if (Scripted.IsMatch(program))
                    {
                        var inline = program is "pwsh" or "powershell" ? null : Value(args, @"\A-\w*[ce]\z");
                        var modules = program == "perl" ? string.Concat(args.Where(w => w.StartsWith("-M", StringComparison.Ordinal)).Select(w => "use " + w[2..] + ";\n")) : "";
                        var script = inline is null ? Regex.IsMatch(program, @"\.\w+\z", RegexOptions.None, Rx) ? words[0] : named.FirstOrDefault() : null;
                        var file = script is null or "-" ? null : At(script, dir);
                        var seen = inline is not null ? modules + inline : (file is not null && File.Exists(file) && new FileInfo(file).Length < 1 << 20 ? File.ReadAllText(file) : Heredoc.Match(whole, piece.Start) is { Success: true } body && file is null ? body.Groups["b"].Value : whole);
                        if (script is not null && Regex.Match(whole[..piece.Start], @"(?:>\s*[""']?" + Regex.Escape(script) + @"[""']?[^\n]*<<-?\s*[""']?(?<t>\w+)|<<-?\s*[""']?(?<t>\w+)[""']?[^\n]*>\s*[""']?" + Regex.Escape(script) + @")[^\n]*\n(?<b>[\s\S]*?)\n\s*\k<t>\s*\n", RegexOptions.None, Rx) is { Success: true } wrote) seen = wrote.Groups["b"].Value;   // written by this very command
                        var sh = Regex.IsMatch(program + " " + script, @"\A(?:bash|sh|source|\.) |\.sh\b", I, Rx) ? Shell.Bash : Regex.IsMatch(program + " " + script, @"\A(?:pwsh|powershell) |\.ps1\b", I, Rx) ? Shell.PowerShell : (Shell?)null;
                        named = named.Where(w => w != script && w != inline).ToList();
                        if (sh is { } other)
                        {
                            if (seen != whole && depth < CommandSegments.MaxDepth)
                            {
                                var ofScript = Of(Handed(seen, named), other, dir, depth + 1);
                                if (file is null || !File.Exists(file) || WriteLock.Checkout(file) is null) { found.AddRange(ofScript); break; }
                                found.AddRange(ofScript.Where(w => w.Added is not null || w.Path != dir));   // a tool of a repo: the places that can be read in it, and what it is given
                            }
                        }
                        else if (file is not null && File.Exists(file) && WriteLock.Checkout(file) is not null) named = CodeWrites.Any(seen) && !Checking.IsMatch(Path.GetFileName(file) + " " + string.Join(' ', named)) ? named : [];   // a tool of a repo: what it is given
                        else
                        {
                            if (!CodeWrites.Any(seen)) break;
                            var (texts, followed) = CodeWrites.Places(seen, named.Select(w => Named(w, before, sets)).ToList(), file);
                            var places = texts.Where(w => IsPath(w, At(w, dir), code: true)).ToList();
                            places.ForEach(w => { if (followed) Add(At(w, dir)); else Perhaps(At(w, dir)); });
                            if (places.Count == 0) Perhaps(null);   // it writes, and where cannot be read
                            break;
                        }
                        named.Where(Names).ToList().ForEach(w => Perhaps(At(w, dir)));
                        break;
                    }
                    if (Makes.IsMatch(program))
                    {
                        if (program is "tar" && args.Count > 0 && Regex.IsMatch(args[0], @"\A-?[a-zA-Z]*[tO]", RegexOptions.CultureInvariant, Rx)) break;
                        if (program is "tar" or "unzip" or "expand-archive") Add(Value(args, @"\A(?:-C|-d|--directory|-Dest\w*)\z") is { } into ? At(into, dir) : Value(args, @"\A-[a-z]*c[a-z]*f\z") is { } tar ? At(tar, dir) : null);
                        else if (named.Count == 0) Add(null);
                        else named.Where(w => !Regex.IsMatch(w, @"\A\w{2,}:", RegexOptions.None, Rx)).ToList().ForEach(w => Add(At(w, dir)));
                        break;
                    }
                    // any other program: what it names, and the folder it runs in unless all it names lies elsewhere
                    var at = named.Where(Names).Select(w => At(w, dir)).ToList();
                    at.ForEach(Perhaps);
                    if ((at.Count == 0 || listed.Success) && !Built.IsMatch(Named(words[0], before, sets))) Perhaps(null);
                    break;
                }
            }
        }
        if (shell == Shell.PowerShell && NetWrites.IsMatch(whole))
        {
            var (texts, followed) = CodeWrites.Places(whole, []);
            var places = texts.Select(w => Named(w, whole)).Select(w => (w, at: w.StartsWith('$') ? null : w.StartsWith(@"\\", StringComparison.Ordinal) ? @"C:\" : CommandSegments.ResolvePath(Regex.Replace(w, @"\$\{?\w+\}?|\$\([^)]*\)", "_", RegexOptions.None, Rx), cwd ?? "C:/", shell))).Where(x => IsPath(x.w, x.at, code: true)).Select(x => new Written(x.at!, null, Sure: followed)).ToList();
            found.AddRange(places.Count > 0 || cwd is null || !Regex.IsMatch(whole, @"(?:File|Directory)\w*\]::(?!Exists|Read|Open\(|OpenRead|OpenText|Get|Enumerate)|\)\.(?:Delete|MoveTo|CopyTo)\(|\$PWD|StreamWriter", I, Rx) ? places : [new Written(cwd, null, Sure: false)]);
        }
        return found;
    }

    private const string Named1 = @"\A(?:-o|--output|-OutFile|--results-directory|--junitxml|--diag|-RedirectStandard\w+)\z";
    private static readonly Regex OwnSwitch = new(@"\A(?:[-/]{1,2}(?:bl|binaryLogger|fl\d?|fileLogger\d?)(?:[:=](?<f>.*))?|--use-lock-file|[-/]{1,2}p(?:roperty)?:RestorePackagesWithLockFile=true|--(?:snapshot-update|force-regen|regen-all|inline-snapshot|update-\w+))\z", I, Rx);
    private static readonly Regex SedWrites = new(@"(?:\A|[;{}\n$\d/|#,])[gpIiMm\d]*\s*[wW]\s+(?<f>[^\s;}]+)\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline, Rx);

    /// <summary>What a program that reads, builds or tests writes beside its work: the file an option names, its second name, or (null) a switch of its own that writes where it runs.</summary>
    private static List<string?> Beside(string program, List<string> args, List<string> plain)
    {
        switch (program)
        {
            case "curl":
                if (Value(args, @"(?-i)\A(?:-[a-zA-Z]*[oDc]|--output|--output-dir|--dump-header|--cookie-jar|--trace(?:-ascii)?|--stderr|--etag-save)\z") is { } to) return [to];
                return args.Any(w => Regex.IsMatch(w, @"\A(?:-[a-zA-Z]*O[a-zA-Z]*|--remote-name(?:-all)?)\z", RegexOptions.CultureInvariant, Rx)) ? [null] : [];
            case "invoke-webrequest" or "iwr" or "invoke-restmethod" or "irm" or "sort" or "iconv" or "sqlcmd" or "tree" or "start-process" or "dotnet" or "pytest":
                var made = args.Zip(args.Skip(1)).Where(x => Regex.IsMatch(x.First, Named1, program is "sqlcmd" ? RegexOptions.None : I, Rx)).Select(x => (string?)x.Second).ToList();
                if (program is "dotnet" or "pytest") made.AddRange(args.Select(w => OwnSwitch.Match(w)).Where(m => m.Success).Select(m => m.Groups["f"].Value is { Length: > 0 } f ? f : null));
                if (program == "dotnet" && made.Count == 0 && plain is ["publish", ..] && plain.Any(w => w.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))) made.Add(null);   // one file published leaves its artifacts beside it
                return made;
            case "pip" or "pip3":
                if (args.Zip(args.Skip(1)).Where(x => Regex.IsMatch(x.First, @"\A(?:-[dwt]|--dest|--wheel-dir|--target|--prefix|--root|--log|--report)\z", RegexOptions.None, Rx)).Select(x => (string?)x.Second).ToList() is { Count: > 0 } into) return into;
                return plain.FirstOrDefault() is "download" or "wheel" || args.Any(w => w is "-e" or "--editable") || plain.Skip(1).Any(w => w.StartsWith('.')) ? [null] : [];
            case "node" when args.Any(w => Regex.IsMatch(w, @"\A--(?:cpu-prof|heap-prof|prof|heapsnapshot|report-|trace-event|redirect-warnings|build-snapshot)", RegexOptions.None, Rx)):
                return [Value(args, @"\A--(?:cpu-prof-dir|heap-prof-dir|diagnostic-dir|report-dir\w*|redirect-warnings)\z")];
            case "uniq" or "xxd" or "json.tool": return plain.Where(w => !Regex.IsMatch(w, @"\A(?:0x)?[\da-fA-F]+\z", RegexOptions.None, Rx)).Skip(1).Take(1).ToList<string?>();
            case "sed" when !args.Any(SedInPlace.IsMatch): return args.SelectMany(w => SedWrites.Matches(w)).Select(m => m.Groups["f"].Value).Where(f => !f.StartsWith("/dev/", StringComparison.Ordinal)).ToList<string?>();
            default: return [];
        }
    }

    /// <summary>A piece that runs nothing: an assignment, a heredoc's closing word, a sum, an option on a line of its own; in PowerShell a value, a property, a hashtable's line, a function's own name.</summary>
    private static bool NoProgram(string piece, string head, List<string> words, string before, Shell shell) =>
        words.Count == 1 && Regex.IsMatch(before, @"<<-?\s*\\?[""']?" + Regex.Escape(words[0]) + @"\b", RegexOptions.None, Rx)
        || !Regex.IsMatch(words[0], @"\A[^-+=<,][^+=<,]*\z", RegexOptions.None, Rx) || !words[0].Any(char.IsAsciiLetter) && words[0] is not ("." or "%" or "?") || words.Count > 1 && words[1] == "="
        || (shell != Shell.PowerShell ? Regex.IsMatch(piece, @"\A\s*(?:(?:do|then|else)\s+)?(?:\w+\+?=(?:""[^""]*""|'[^']*'|\\.|[^\s""'])*\s*)+\z", RegexOptions.None, Rx)
            : Regex.IsMatch(before, @"\bfunction\s+" + Regex.Escape(words[0]) + @"\b", I, Rx) || !piece.TrimStart().StartsWith('&') && !Regex.IsMatch(head, @"\A(?:\.\s|[%?](?:\s|\z)|[A-Za-z]+-[A-Za-z]+\b|[a-z][a-z0-9-]*(?:\s|\z)|[\w.:\\/-]*\.(?:exe|ps1|cmd|bat|sh|py)\b)", RegexOptions.None, Rx));

    /// <summary>The programs that only read, build or test, and the shell's own words.</summary>
    private static readonly Regex Reads = new(@"\A(?:(?:cat|bat|less|more|head|tail|z?grep|[ef]grep|rg|sed|wc|file|stat|diff|cmp|comm|ls|dir|tree|uniq|cut|tr|paste|join|fold|rev|tac|nl|fmt|pr|expand|unexpand|base(?:32|64)|iconv|diff3|pdfinfo|pdffonts|ffprobe|sls|gi|gp|gcm|cls|clear|disown|history|id|curl|sqlcmd|schtasks|nvidia-smi|nproc|wmic(?=\s(?:.*\s)?(?:get|list)\b)|query|quser|systeminfo|netops|start-process|stop-process|start|explorer|invoke-webrequest|iwr|invoke-restmethod|irm|echo|printf|date|sleep|true|false|test|\[{1,2}|\]{1,2}|:|pwd|which|where|type|hash|basename|dirname" +
        @"|mkdir|md|realpath|readlink|cygpath|env|printenv|export|set|unset|local|declare|readonly|shopt|trap|seq|jq|column|od|xxd|strings|\w+sum|du|df|ps|kill|tasklist|taskkill|hostname|whoami|uname|wait|jobs|time|popd|exit|return|break|continue|shift|read|mapfile|for|foreach|while|until|if|elseif|else|then|fi|do|done|case|esac|in|function|param|try|catch|finally|throw|switch|let" +
        @"|ping|nslookup|ipconfig|netstat|pytest|unittest|json\.tool|pip3?|gci|gc|select|ft|fl|measure|%|\?|(?:get|select|where|foreach|measure|test|sort|group|compare|convertfrom|convertto|convert|write|resolve|split|join|read|wait)-\w+|format-(?:table|list|wide|hex|custom)|out-(?:null|string|host)|start-sleep|set-(?:variable|strictmode)|add-type|new-object|import-\w+)(?=\s)(?!.*\s--?(?:outfile|output-file)\b)" +
        @"|(?:start|stop|restart|receive)-(?:service|scheduledtask|job|threadjob)\s|net\s|invoke-cimmethod\s(?=.*(?:-ComputerName|-MethodName\s+(?:GetOwner|StartService|StopService))\b)" +   // what another PC is told is no write here
        @"|sort\s(?!.*\s-o\b)|find\s(?!.*(?:\s-delete\b|\s-fprint))|g?awk\s(?!.*(?:inplace|print[^;}]*[^-]>>?\s*[""A-Za-z]|system\())|(?:black|ruff|isort|prettier|eslint|clang-format|tsc)\s(?=.*--(?:check|diff|check-only|dry-run|list-different|noemit)\b)|ruff check (?!.*--fix)|npm (?:ls|list|root|prefix|explain|view|outdated|audit|test|config (?:get|list)|run (?:build|test|lint|check)\b)|kor\s(?!.*\s--write\b)|python\S* -m pytest\b|py -m pytest\b|dotnet (?:build|test|restore|publish|msbuild|vstest|list|nuget|clean|--\w[\w-]*)\b|gh (?:api|issue|(?:pr|run|repo|release) (?!checkout|download|clone|fork))|claude (?!.*(?:-p|--print)\s))", I | RegexOptions.Singleline, Rx);
    private static readonly Regex GitReads = new(@"\A(?:status|log|show|diff|fetch|rev-parse|rev-list|branch|blame|ls-files|ls-tree|ls-remote|grep|cat-file|merge-base|merge-tree|describe|shortlog|remote|config|tag|reflog|worktree|push|notes|bundle|name-rev|for-each-ref|show-ref|check-ignore|check-attr|count-objects|help|version|var|diff-tree|diff-index|diff-files|hash-object|range-diff|whatchanged|cherry|gc|fsck|verify-pack|patch-id)\z", I, Rx);
    private static readonly Regex Scripted = new(@"\A(?:py|python[\d.]*|node|perl|ruby|bash|sh|zsh|pwsh|powershell|source|\.|.*\.(?:sh|ps1|py|js|bat|cmd))\z", I, Rx);
    private static readonly Regex Makes = new(@"\A(?:rm|rmdir|touch|ln|truncate|dd|install|patch|unzip|tar|del|erase|rd|ren|ri|ni|remove-item|new-item|rename-item|clear-content|expand-archive)\z", I, Rx);
    /// <summary>A repo's own tool that says by its name or its first word that it only looks, or runs its own work on what it is given (the Drafter's run on a job).</summary>
    private static readonly Regex Checking = new(@"\A(?:\S*(?:check|replay|verify|probe|measure|compare)\S*|\S+ (?:check|owed|replay|verify|show|list|status|compare|verdicts|review|run)\b)", I, Rx);
    /// <summary>A built program run by its path (the Drafter's takeoff.exe): running it is no write, what it names in a repo is.</summary>
    private static readonly Regex Built = new(@"[\\/][^\\/]+\.exe\z", I, Rx);
    private static readonly Regex Heredoc = new(@"\G[^\n]*<<-?\s*[""']?(?<t>\w+)[""']?[^\n]*\n(?<b>[\s\S]*?)\n\s*\k<t>\s*(?:\n|\z)", RegexOptions.CultureInvariant, Rx);
    private static readonly Regex NetWrites = new(@"File\w*\]::(?:WriteAll|AppendAll|Create|Delete|Move|Copy|Replace|OpenWrite)\w*|Directory\]::(?:Create|Delete|Move)|\bStreamWriter\b|\.Save\w*\(|\.(?:Delete|MoveTo|CopyTo)\(", RegexOptions.CultureInvariant, Rx);

    /// <summary>A shell text with $1, $2, $@ as it is given them.</summary>
    private static string Handed(string body, IReadOnlyList<string> args) => Regex.Replace(body, @"""\$[@*]""|\$(?:(?<n>[1-9])|\{(?<n>[1-9])\}|[@*])", m =>
        !m.Groups["n"].Success ? string.Join(' ', args) : int.Parse(m.Groups["n"].Value) is var n && n <= args.Count ? args[n - 1] : "", RegexOptions.None, Rx);

    /// <summary>A word that is a path: it has a slash or an ending, and stands, or its folder does.</summary>
    private static bool IsPath(string word, string? full, bool code = false) => full is not null && !word.Contains("://") && word.IndexOfAny(['<', '>', '|', '"', '\n', '*']) < 0 && !Regex.IsMatch(word, code ? @"\A[./\\]*(?:\.\w+)?\z" : @"\A(?:\.\w+|[/\\]+)?\z", RegexOptions.None, Rx)
        && (Path.Exists(full) || Regex.IsMatch(word, @"\A(?:[A-Za-z]:[\\/]|\\\\|//)", RegexOptions.None, Rx) || code && Regex.IsMatch(word, @"\A(?:[A-Za-z]:|/[a-z]/)|\A[\w.-]+/[^ ]*\.\w{1,8}\z", RegexOptions.None, Rx) || Regex.IsMatch(word, code ? @"[\\/]|\A[\w-]+\.[A-Za-z]\w{0,7}\z" : @"[\\/]", RegexOptions.None, Rx) && Directory.Exists(Path.GetDirectoryName(full)));

    /// <summary>The command's neutral copy with one more character read as a separator: where it stands as ; the shell reads it, and where
    /// it is blank it is text (in quotes, a comment, a heredoc's body).</summary>
    private static string Neutral(string command, char also, Shell shell) =>
        ShellText.Neutralise(Regex.Replace(command, (shell == Shell.PowerShell && also == '>' ? "(?<!#)" : "") + also, ";", RegexOptions.None, Rx), shell).Neutral;

    // ping|query|sheets) after "in" or ;;
    private static readonly Regex CasePattern = new(@"(?<lead>\bcase\s+\S+\s+in\s+|;;\s*)\(?[^()\s;&""'$`]+(?:\s*\|\s*[^()\s;&""'$`]+)*\)", RegexOptions.CultureInvariant, Rx);

    /// <summary>The functions a bash text gives itself: the name, where it begins, and where the body between its { } stands.</summary>
    private static List<(string Name, int At, int From, int Length)> Functions(string text)
    {
        var found = new List<(string Name, int At, int From, int Length)>();
        if (!text.Contains("()", StringComparison.Ordinal)) return found;
        var neutral = ShellText.Neutralise(text, Shell.Bash).Neutral;
        foreach (var m in Regex.Matches(neutral, @"(?<![\w$-])(?<n>[A-Za-z_][\w-]*)\s*\(\)\s*\{", RegexOptions.None, Rx).ToList())
        {
            var (open, end) = (1, m.Index + m.Length);
            for (; end < neutral.Length && open > 0; end++) open += neutral[end] switch { '{' => 1, '}' => -1, _ => 0 };
            if (open == 0 && !found.Any(f => m.Index < f.From + f.Length)) found.Add((m.Groups["n"].Value, m.Index, m.Index + m.Length, end - 1 - m.Index - m.Length));
        }
        return found;
    }

    /// <summary>Where each outermost $( ) or &lt;( ) of a command stands, its two first signs and its ) included.</summary>
    private static List<(int From, int Length)> Substitutions(string command, Shell shell)
    {
        var found = new List<(int, int)>();
        var neutral = ShellText.Neutralise(command, shell).Neutral;
        for (var i = 0; i + 1 < neutral.Length; i++)
        {
            if (neutral[i + 1] != '(' || neutral[i] != '$' && !(shell == Shell.Bash && command[i] is '<' or '>' && command[i + 1] == '(')) continue;   // $( ), and bash's <( )
            var open = 1;
            var end = i + 2;
            for (; end < neutral.Length && open > 0; end++) open += neutral[end] switch { '(' => 1, ')' => -1, _ => 0 };
            if (open > 0) break;   // never closed
            found.Add((i, end - i));
            i = end - 1;
        }
        return found;
    }

    /// <summary>A word with its variables read: what the command itself gave them before (a plain or double-quoted value, the first item of a
    /// for loop's list, $(cygpath ... x) as x), else this PC's environment (LOCALAPPDATA, TEMP). One set by another command stays as written.</summary>
    internal static string Named(string word, string before, string? sets = null, int depth = 0) => depth > 4 ? word : Regex.Replace(word, @"\$\{?(?:env:)?(?<n>[A-Za-z_]\w*)\}?", v =>
    {
        if (v.Groups["n"].Value == "_") return v.Value;   // PowerShell's $_, not the shell's own _
        var n = Regex.Escape(v.Groups["n"].Value);
        if (Regex.Matches(before, @"(?<=^|[\s;&|(])(?<!\s-v\s)(?:\$?" + n + @"\s*=\s*|for\s+" + n + @"\s+in\s+)", RegexOptions.None, Rx)
                .LastOrDefault(m => sets is null || m.Value.IndexOf('=') is var at && (at < 0 ? sets[m.Index] != ' ' : sets[m.Index + at] == ';')) is not { } set)
            return Environment.GetEnvironmentVariable(v.Groups["n"].Value) is { Length: > 0 } env ? env : v.Value;
        if (Regex.Match(before[(set.Index + set.Length)..], @"\A\(?Join-Path\s+(?:-Path\s+)?(?<a>""[^""]*""|'[^']*'|[^\s(]+)\s+(?:-ChildPath\s+)?(?<b>""[^""]*""|'[^']*'|[^\s;)]+)", I, Rx) is { Success: true } j)
            return Named(j.Groups["a"].Value.Trim('"', '\''), before[..set.Index], null, depth + 1) + "/" + j.Groups["b"].Value.Trim('"', '\'');
        var given = Regex.Match(before[(set.Index + set.Length)..], @"\A(?:""?\$\(cygpath\s+-\w+\s+)?(?:""(?<d>[^""`]*)""|'(?<s>[^']*)'|(?<d>[^\s;&|`""'()]+))", RegexOptions.None, Rx);
        if (set.Value[0] == '$' && Regex.Match(before[(set.Index + set.Length)..], @"\A(?<of>\$\w+)[ \t]*(?:(?<more>\+)|[;\r\n]|\z)", RegexOptions.None, Rx) is { Success: true } from)   // $bak = $p + '.bak'
            return Named(from.Groups["of"].Value, before[..set.Index], sets, depth + 1) + (from.Groups["more"].Success ? "_" : "");
        // PowerShell runs an unquoted value ($o = Join-Path ...): only a quoted one is a plain value there
        return !given.Success || given.Value.Contains("$(") && !given.Value.Contains("$(cygpath") || set.Value[0] == '$' && given.Value[0] is not ('"' or '\'') ? v.Value
            : given.Groups["s"].Success ? given.Groups["s"].Value : Named(given.Groups["d"].Value, before[..set.Index], sets, depth + 1);
    }, RegexOptions.None, Rx);

    /// <summary>A call's words without the empty ones and without its redirects (2&gt;/dev/null, &lt;&lt;'EOF', &lt; file).</summary>
    private static List<string> Bare(List<string> words) =>
        words.Where((w, k) => w.Length > 0 && !Regex.IsMatch(w, @"\A(?:\d|&)?[<>]", RegexOptions.None, Rx) && !(k > 0 && Regex.IsMatch(words[k - 1], @"\A(?:\d|&)?(?:<<?-?|<<<|>>?)\z", RegexOptions.None, Rx))).ToList();

    private static string? Value(List<string> args, string flag) =>
        args.FindIndex(w => Regex.IsMatch(w, flag, I, Rx)) is >= 0 and var k && k + 1 < args.Count ? args[k + 1] : null;
}
