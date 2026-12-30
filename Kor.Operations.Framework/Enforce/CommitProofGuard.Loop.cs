namespace Kor.Operations.Framework.Enforce;

/// <summary>The push door's own reading of Codex's answer, lent to kor loop (Loop/LoopCommand.cs), so there is one reader. It adds
/// nothing to R7. What the door calls GO is GO here; a first line of HOLD or NO is a HOLD.</summary>
public static partial class CommitProofGuard
{
    /// <summary>GO, HOLD, or the answer's first line when it is neither; and its pin, when it has one.</summary>
    public static (string Says, string? Pin) ReadAnswer(string file, GoPlaces? places = null)
    {
        var a = Answer(file, new[] { Path.GetDirectoryName(file)!, (places ?? GoPlaces.Live).Briefs });
        return (a.Go ? "GO" : a.Says is "HOLD" or "NO" ? "HOLD" : a.Says, a.Pin);
    }
}
