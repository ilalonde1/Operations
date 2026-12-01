namespace Kor.Operations.Framework.Start;

/// <summary>Shared start-docs gate helpers. KOR_START_GATE now lifts only start-docs.</summary>
public static class StartGate
{
    public const int MaxDenials = 6;

    /// <summary>Parallel calls of one turn are refused together and count once: a refusal inside this window of the last is the same refusal.</summary>
    public static readonly TimeSpan SameRefusal = TimeSpan.FromSeconds(20);

    /// <summary>The refusal count after this refusal.</summary>
    public static int NextDenied(int denied, DateTime? lastAt, DateTime now) =>
        lastAt is { } at && now - at < SameRefusal ? Math.Max(denied, 1) : denied + 1;

    public sealed record Decision(bool Allow, string Reason);

    /// <summary>KOR_START_GATE=off: lifts start-docs for reviewer and judge sessions, which have no start.</summary>
    public static bool Lifted(Func<string, string?> env) => string.Equals(env("KOR_START_GATE"), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whole lines of a transcript being written by Claude Code (opened for shared read).</summary>
    public static IEnumerable<string> ReadLines(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        for (var line = sr.ReadLine(); line is not null; line = sr.ReadLine()) yield return line;
    }

}
