using System.Text;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Board;

/// <summary>One board row and the exact text that must have been reviewed. No CLI overrides of file text.</summary>
public sealed record BoardAddRequest(IReadOnlyDictionary<string, string> Fields, string CanonicalText)
{
    internal static readonly string[] Keys = ["Owner", "What", "DoneWhen", "Budget", "State", "BlockedOn", "Evidence", "RecordedBy"];
    private static readonly string[] Flags = ["--owner", "--what", "--done-when", "--budget", "--state", "--blocked-on", "--evidence", "--recorded-by"];
    // Verified in sys.columns on 2026-11-30 (nvarchar lengths in UTF-16 units, not Unicode code points).
    // What, DoneWhen and Evidence are nvarchar(max). Migrations: KOR.Drafter/db/137 and db/163.
    private static readonly Dictionary<string, int> Limits = new()
        { ["Owner"] = 60, ["RecordedBy"] = 100, ["BlockedOn"] = 400, ["Budget"] = 400, ["State"] = 10 };

    public static BoardAddRequest Parse(string[] args)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        string? file = null;
        for (var i = 0; i < args.Length; i++)
        {
            var flag = args[i];
            var index = Array.IndexOf(Flags, flag);
            if (flag != "--file" && index < 0) throw new ArgumentException($"unknown argument {flag}");
            if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"{(index >= 0 ? Keys[index] : "--file")} needs a value");
            if (flag == "--file")
            {
                if (file is not null) throw new ArgumentException("duplicate --file");
                file = args[i];
            }
            else if (!fields.TryAdd(Keys[index], Newlines(args[i]))) throw new ArgumentException($"duplicate {Keys[index]}");
        }
        if (file is not null)
        {
            if (fields.Count > 0) throw new ArgumentException("--file cannot be combined with field flags; review the complete file");
            var bytes = File.ReadAllBytes(file);
            if (bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
                throw new ArgumentException("--file starts with a UTF-8 BOM; save without a BOM");
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { throw new ArgumentException("--file must be UTF-8; save without a BOM"); }
            fields = ParseFile(text);
            ApplyDefaults(fields);
            Validate(fields);
            return new(fields, text);
        }
        ApplyDefaults(fields);
        Validate(fields);
        foreach (var pair in fields)
        {
            var lines = pair.Value.Split('\n');
            for (var i = 1; i < lines.Length; i++)
                if (KeyAtStart(lines[i].TrimStart()) is not null)
                    throw new ArgumentException($"{pair.Key} value line {i + 1} starts with a known key; change that label so it is not a field name");
        }
        // Defaults are included so the exported file records the same attribution even in another session.
        var canonical = string.Join("\n", Keys.Where(fields.ContainsKey).Select(key => key + ": " + fields[key]));
        // The file grammar consumes one final line terminator. Keep a newline belonging to the final value.
        if (canonical.EndsWith('\n')) canonical += "\n";
        return new(fields, canonical);
    }

    private static string Newlines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');
    private static string? KeyAtStart(string line) => Keys.FirstOrDefault(key => line.StartsWith(key + ":", StringComparison.Ordinal));

    private static Dictionary<string, string> ParseFile(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = Newlines(text).Split('\n');
        string? current = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (i == lines.Length - 1 && line.Length == 0) break; // final newline terminates the last block
            var key = KeyAtStart(line);
            if (key is not null)
            {
                var value = line[(key.Length + 1)..];
                if (value.StartsWith(' ')) value = value[1..];
                if (!fields.TryAdd(key, value)) throw new ArgumentException($"duplicate {key} at line {i + 1}; a value line cannot start with a known key");
                current = key;
            }
            else
            {
                if (KeyAtStart(line.TrimStart()) is { } ambiguous)
                    throw new ArgumentException($"value line {i + 1} starts with known key {ambiguous}; change that label");
                if (current is null) throw new ArgumentException($"line {i + 1} must start with a known field key");
                fields[current] += "\n" + line;
            }
        }
        return fields;
    }

    private static void ApplyDefaults(Dictionary<string, string> fields)
    {
        fields.TryAdd("State", "open");
        var session = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
        session = string.IsNullOrEmpty(session) ? "unknown" : session[..Math.Min(8, session.Length)];
        fields.TryAdd("RecordedBy", $"{Git.ModuleOf(Environment.CurrentDirectory)} session {session}");
    }

    private static void Validate(Dictionary<string, string> fields)
    {
        foreach (var key in new[] { "Owner", "What", "DoneWhen", "Budget", "RecordedBy" })
            if (!fields.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                throw new ArgumentException($"{key} is required");
        foreach (var pair in Limits)
            if (fields.TryGetValue(pair.Key, out var value) && value.Length > pair.Value)
                throw new ArgumentException($"{pair.Key} exceeds its {pair.Value}-character column limit ({value.Length} UTF-16 units)");
        if (fields["State"] is not ("open" or "blocked")) throw new ArgumentException("State must be open or blocked");
        if (fields["State"] == "blocked" && (!fields.TryGetValue("BlockedOn", out var blocked) || string.IsNullOrWhiteSpace(blocked)))
            throw new ArgumentException("BlockedOn is required for State blocked (--blocked-on)");
    }
}
