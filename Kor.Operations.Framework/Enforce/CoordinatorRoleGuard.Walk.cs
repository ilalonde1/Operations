using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

public static partial class CoordinatorRoleGuard
{
    /// <summary>One segment of a command as <see cref="ShellWalk"/> met it: words with the command's own literal variables
    /// expanded, and the folder it runs in (null = unknown). Assigned: a literal assignment, no command (no words).
    /// MovesDir: cd, pushd, popd and their names; the folder changes after the step.</summary>
    internal sealed record ShellStep(CommandSegment Segment, bool Assigned, string Program, List<string> Words, List<string> Redirects,
        string? Dir, List<string> Outputs, bool MovesDir)
    {
        public List<string> Rest { get; } = Words.Skip(1).ToList();
    }

    /// <summary>The one walk of a command's segments that follows cd, pushd, popd, assigned variables and sub-shell scope
    /// (moved out of ShellDecision so <see cref="KorInstallGuard"/> reads a command the same way). Its limits are
    /// <see cref="CommandSegments"/>' and <see cref="ShellState"/>'s.</summary>
    internal sealed class ShellWalk(string input, Shell shell, string? cwd)
    {
        private int? _skipBelow;
        private int _depth;

        /// <summary>The folder after the last step taken.</summary>
        public string? Dir { get; private set; } = cwd;

        /// <summary>Leave out what the current step's script or sub-shell runs; later commands at its own depth are still given.</summary>
        public void SkipChildren() => _skipBelow = _depth;

        public IEnumerable<ShellStep> Steps()
        {
            string? previous = null;
            var stack = new Stack<string?>();
            var state = new ShellState(input, shell);
            // State is scoped by depth so a child cd cannot move its parent.
            var frames = new Dictionary<int, (string? Dir, string? Previous, Stack<string?> Stack, ShellState State)>();
            foreach (var seg in CommandSegments.Of(ShellState.ProtectAssignments(input, shell), shell, Dir))
            {
                if (_skipBelow is { } skip && seg.Depth > skip) continue;
                _skipBelow = null;
                if (seg.Depth > _depth)
                {
                    frames[_depth] = (Dir, previous, new Stack<string?>(stack.Reverse()), state);
                    stack = new Stack<string?>(stack.Reverse());
                    state = state.Copy();
                }
                else if (seg.Depth < _depth && frames.TryGetValue(seg.Depth, out var frame))
                    (Dir, previous, stack, state) = frame;
                _depth = seg.Depth;
                if (state.Assign(seg.Text, seg.Shell))
                {
                    yield return new(seg, true, "", new(), new(), Dir, state.Outputs, false);
                    continue;
                }
                var (words, redirects) = state.Parse(seg.Text, seg.Shell);
                if (words.Count == 0) continue;
                if (words[0] is "&" or "." && words.Count > 1) words.RemoveAt(0);
                var program = Prog(words[0]);
                var changes = ChangesDir.Contains(program);
                var pops = program is "popd" or "pop-location";
                var step = new ShellStep(seg, false, program, words, redirects, Dir, state.Outputs, changes || pops);
                state.CheckOutputs(program, step.Rest, Dir);
                yield return step;
                if (changes)
                {
                    var rest = step.Rest;
                    var target = rest.Contains("-") ? "-" : Named(rest, "-path", "-literalpath") ?? Arguments(rest, program).FirstOrDefault();
                    if (program is "pushd" or "push-location") stack.Push(Dir);
                    // Preserve an unknown variable for the remedy text, never a raw relative cwd that ResolvePath could
                    // anchor to the hook process's directory on the next segment.
                    var next = target == "-" ? previous : Resolve(target, Dir)
                        ?? (target is not null && ShellState.HasVariable(target) ? target : null);
                    previous = Dir;
                    Dir = next; // unknown cd must NOT leave the old cwd in effect
                }
                else if (pops)
                {
                    previous = Dir;
                    Dir = stack.Count > 0 ? stack.Pop() : null;
                }
            }
        }
    }

    /// <summary>Where a copy, move or rename puts its file, as written; null when it names none.</summary>
    internal static string? CopyDestination(string program, List<string> rest, List<string> args) =>
        Named(rest, "-destination", "-dest", "-target-directory", "-t") ?? (program == "robocopy" ? args.ElementAtOrDefault(1) : args.LastOrDefault());

    internal static bool CopiesOrMoves(string program) => Copies.Contains(program) || Moves.Contains(program) || program == "robocopy";
}
