namespace Kor.Operations.Framework.Start;

/// <summary>
/// StartVerb's pre-read option checks, also used on wired starts by enrollment. Takes the words after the verb and
/// the hook flag, returning the original first error or null. Uses kor's parser (including global valued options,
/// repeated --owner, last-value-wins and int.TryParse); --hook is removed before parsing, just as CLI dispatch does.
/// Pure: no database, filesystem, shell execution or rendered output. Does not validate later board/data-dependent
/// checks or prove a hook runs. A correctly parsed start can still fail its database read at session start.
/// Accepts board paging and records-only newest summaries; it cannot detect a missing hook's near-full warning.
/// RESUME is unpaged; --resume-part belongs only to record (ignored by its unsplit text renderer).
/// </summary>
public static class StartOptions
{
    public static string? Validate(IReadOnlyList<string> args, bool hook)
    {
        var o = CommandOptions.Parse(new[] { "start" }.Concat(args.Where(a => a != "--hook")).ToArray());
        if (o.Positional.Skip(1).FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal)) is { } unknown)
            return $"unknown option '{unknown}'";
        if (o.Get("--module") is null) return "start needs --module <lane>";
        var part = o.Get("--part") ?? "all";
        if (part is not ("record" or "resume" or "state" or "memory" or "records" or "board" or "all"))
            return $"--part is record, resume, state, memory, records, board or all, not '{part}'";
        if (o.Get("--resume-part") is not null && part != "record") return "--resume-part belongs to --part record";
        var plans = o.All("--plan");
        if (plans.Count > 0 && part is not ("board" or "all")) return "--plan belongs to --part board or all";
        if (plans.Count > 0 && o.Get("--tag") is not null && o.Owners.Count == 0)
            return "--plan needs --owner on a tagged board: plan titles are not filtered by tag";
        if (o.Get("--index") is not null && part != "memory") return "--index belongs to --part memory";
        if (hook && o.Get("--text") is not null)
            return "--hook prints the SessionStart JSON and --text prints plain text: give one (review row 194)";
        if (hook && part == "all")
            return "--hook prints ONE part's SessionStart JSON: --part record, resume, state, memory, records or board (one hook entry each)";
        int Count(string name) => o.Get(name) is null ? 1 : o.Int(name) ?? throw new ArgumentException($"{name} takes a whole number, not '{o.Get(name)}'");
        try
        {
            var pages = Count("--pages");
            var page = Count("--page");
            var paged = o.Get("--page") is not null || o.Get("--pages") is not null;
            if (o.Get("--newest") is not null)
            {
                if (part != "records") return "--newest belongs to --part records";
                if (paged) return "--newest cannot be combined with --page or --pages";
                if (Count("--newest") < 1) return "--newest needs a whole number >= 1";
            }
            if (part is not ("memory" or "records" or "board") && paged) return "--page and --pages belong to --part memory, records or board";
            return pages < 1 || page < 1 || page > pages ? $"--page {page} --pages {pages}: need 1 <= page <= pages" : null;
        }
        catch (ArgumentException e) { return e.Message; }
    }
}
