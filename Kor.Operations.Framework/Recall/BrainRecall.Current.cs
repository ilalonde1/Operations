using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Kor.Operations.Framework.Recall;

/// <summary>
/// <c>kor recall "text"</c>, <c>--as-of</c> and <c>--job</c> without reading the whole store (30 Dec: 8.5 s a call, 2.8 s of it 14 MB over
/// the line and most of the rest splitting it into words). <see cref="Current"/> gives the SAME index <see cref="Build"/> would give at that
/// moment, for the words asked about: the database says which records are live and a hash of what each one says; the hook's index file
/// (<see cref="Save"/>) supplies every record whose hash is unchanged, and only the others are read. The open board rows (64, 0.1 s) are read
/// whole on every call and never taken from the file.
///
/// WHY A HASH AND NOT A DATE: kor_brain.py retires and supersedes without moving UpdatedAtUtc, so a date would miss it. A record that left
/// the live set is simply not in the database's answer; an older copy it hid comes back (every live row's copy key is in the file, and a copy
/// that becomes the newest is read). <c>--as-of</c> is the database's own filter on the same list, so the copy rule is applied after it, as Build does.
///
/// WHOLE BUILD INSTEAD when the file is missing, has no ROWS part, was written by another build of this assembly (its words may be split
/// differently), over <see cref="MostRead"/> records would have to be read, or a record changed between two reads (READ COMMITTED fallback only).
///
/// WHAT IT DOES NOT COVER: a file whose docs or postings were altered by hand under an unchanged ROWS part is believed, as the hook believes it.
/// </summary>
public static partial class BrainRecall
{
    /// <summary>Over this many records to read, the whole build costs about the same.</summary>
    public const int MostRead = 1_500;

    /// <summary>Every live record, copies included: what it says as a hash, and the copy key (<see cref="CopyKey"/>).</summary>
    public sealed record LiveRow(int Id, string Hash, string Key);

    private const string LiveWhere = "WHERE RetiredAtUtc IS NULL AND Status <> N'superseded' AND (@asOf IS NULL OR CreatedAtUtc <= @asOf) ";

    /// <summary>Every column of a record the index is made from, hashed by the server (16 bytes of SHA-256). Style 121 keeps the date's offset.</summary>
    private const string RowHash =
        "CAST(HASHBYTES('SHA2_256', CONCAT(Kind, NCHAR(1), Lane, NCHAR(1), Name, NCHAR(1), Description, NCHAR(1), " +
        "CONVERT(nvarchar(40), COALESCE(UpdatedAtUtc, CreatedAtUtc), 121), NCHAR(1), LEFT(Body, @bodyChars))) AS binary(16))";

    /// <summary>The build of this assembly: a file from another build may hold words split by other rules.</summary>
    internal static string Stamp => typeof(BrainRecall).Module.ModuleVersionId.ToString("N");

    internal static string CopyKey(string name, string desc) =>
        Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(name + "\u0001" + desc)).AsSpan(0, 16));

    /// <summary>A record as the index holds it: its doc and its words' text.</summary>
    internal sealed record Entry(Doc Doc, string Text, LiveRow Row);

    /// <summary>The index over the live records and open rows of this moment, holding the postings of <paramref name="terms"/> (all of them
    /// after a whole build). <paramref name="read"/>: the records read from the database, null after a whole build.</summary>
    public static Index Current(BrainDb brain, BrainDb board, IReadOnlySet<string> terms, string path, DateTime? asOfUtc, out int? read)
    {
        read = null;
        Index? file;
        try { file = Load(path, terms, rows: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or System.Text.Json.JsonException) { file = null; }
        if (file?.Rows is not null)
        {
            var live = LiveIds(brain, asOfUtc);
            if (Merge(file, live, ids => ReadEntries(brain, ids), () => ReadBoard(board, asOfUtc, 60), terms, out var n) is { } merged)
            {
                read = n;
                return merged;
            }
        }
        var whole = Build(brain, board, asOfUtc);
        if (asOfUtc is null)
            try { Save(whole, path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next call builds whole again */ }
        return whole;
    }

    /// <summary>The file's index brought to <paramref name="live"/> (the database's live records, newest id first). No database of its own, so
    /// it is tested on made-up rows. Null when a whole build must be made instead.</summary>
    internal static Index? Merge(Index file, IReadOnlyList<(int Id, string Hash)> live, Func<IReadOnlyList<int>, List<Entry>> readRecords,
                                 Func<List<(Doc Doc, string Text)>> readBoard, IReadOnlySet<string> terms, out int read)
    {
        read = 0;
        var known = file.Rows!.ToDictionary(r => r.Id);
        var fresh = new Dictionary<int, Entry>();
        var hashes = live.ToDictionary(l => l.Id, l => l.Hash);
        bool Read(List<int> ids)
        {
            if (ids.Count == 0) return true;
            if (fresh.Count + ids.Count > MostRead) return false;
            foreach (var e in readRecords(ids)) fresh[e.Row.Id] = e;
            return ids.All(id => fresh.TryGetValue(id, out var e) && e.Row.Hash == hashes[id]);
        }
        if (!Read(live.Where(l => !known.TryGetValue(l.Id, out var k) || k.Hash != l.Hash).Select(l => l.Id).ToList())) return null;

        // the newest live id of each copy stands for it, as in Build
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keep = live.Where(l => seen.Add(fresh.TryGetValue(l.Id, out var e) ? e.Row.Key : known[l.Id].Key)).Select(l => l.Id).ToList();
        var inFile = new Dictionary<int, int>();
        for (var i = 0; i < file.Docs.Count; i++) if (!file.Docs[i].Board) inFile[file.Docs[i].Id] = i;
        if (!Read(keep.Where(id => !fresh.ContainsKey(id) && !inFile.ContainsKey(id)).ToList())) return null;
        read = fresh.Count;

        var docs = new List<Doc>();
        var len = new List<int>();
        var moved = new int[file.Docs.Count];
        Array.Fill(moved, -1);
        var postings = new Dictionary<string, List<(int Doc, int Tf)>>(StringComparer.Ordinal);
        void AddPosting(string w, int doc, int tf)
        {
            if (!postings.TryGetValue(w, out var list)) postings[w] = list = new List<(int, int)>();
            list.Add((doc, tf));
        }
        void AddRead(Doc doc, string text)
        {
            var words = Words(text);
            foreach (var g in words.Where(terms.Contains).GroupBy(w => w, StringComparer.Ordinal)) AddPosting(g.Key, docs.Count, g.Count());
            docs.Add(doc);
            len.Add(words.Count);
        }
        foreach (var id in keep)
        {
            if (fresh.TryGetValue(id, out var e)) { AddRead(e.Doc, e.Text); continue; }
            var at = inFile[id];
            moved[at] = docs.Count;
            docs.Add(file.Docs[at]);
            len.Add(file.Len[at]);
        }
        foreach (var (doc, text) in readBoard()) AddRead(doc, text);
        foreach (var (w, list) in file.Postings)
            foreach (var (d, tf) in list)
                if (moved[d] >= 0) AddPosting(w, moved[d], tf);
        foreach (var list in postings.Values) list.Sort((a, b) => a.Doc.CompareTo(b.Doc));   // Build's order: it decides the last tie
        return new Index { BuiltUtc = DateTime.UtcNow, Docs = docs, Len = len.ToArray(), AvgLen = Average(len), Postings = postings };
    }

    private static double Average(IReadOnlyCollection<int> len) => Math.Max(1.0, len.DefaultIfEmpty(0).Average());

    private static List<(int Id, string Hash)> LiveIds(BrainDb brain, DateTime? asOfUtc)
    {
        using var c = brain.Command($"SELECT Id, {RowHash} FROM brain.Memory {LiveWhere}ORDER BY Id DESC;", 60);
        c.Parameters.Add("@bodyChars", SqlDbType.Int).Value = BodyChars;
        c.Parameters.Add("@asOf", SqlDbType.DateTime2).Value = (object?)asOfUtc ?? DBNull.Value;
        using var r = c.ExecuteReader();
        var list = new List<(int, string)>();
        while (r.Read()) list.Add((r.GetInt32(0), Convert.ToHexString((byte[])r.GetValue(1))));
        return list;
    }

    /// <summary>The live records, newest id first: all of them (as of a moment), or only <paramref name="ids"/>.</summary>
    private static List<Entry> ReadEntries(BrainDb brain, IReadOnlyList<int>? ids, DateTime? asOfUtc = null, int commandSeconds = 60)
    {
        using var c = brain.Command(
            $"SELECT Id, Kind, Lane, Name, Description, LEFT(Body, @bodyChars), COALESCE(UpdatedAtUtc, CreatedAtUtc), {RowHash} FROM brain.Memory " +
            LiveWhere + (ids is null ? "" : "AND Id IN (SELECT v.Id FROM OPENJSON(@ids) WITH (Id int '$') v) ") + "ORDER BY Id DESC;", commandSeconds);
        c.Parameters.Add("@bodyChars", SqlDbType.Int).Value = BodyChars;
        c.Parameters.Add("@asOf", SqlDbType.DateTime2).Value = (object?)asOfUtc ?? DBNull.Value;
        if (ids is not null) c.Parameters.Add("@ids", SqlDbType.NVarChar, -1).Value = "[" + string.Join(',', ids.Select(i => i.ToString(CultureInfo.InvariantCulture))) + "]";
        using var r = c.ExecuteReader();
        string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
        var list = new List<Entry>();
        while (r.Read())
        {
            var (id, kind, name, desc, body) = (r.GetInt32(0), S(1), S(3), S(4), S(5));
            var decided = kind is "decision" or "dead-end";
            var whole = $"{desc}\n{body}";
            list.Add(new Entry(new Doc($"#{id}", id, false, kind, S(2), name, FirstSentence(desc.Length > 0 ? desc : body, 600),
                                       decided ? whole[..Math.Min(whole.Length, DecisionTextChars)] : "", r.IsDBNull(6) ? null : r.GetDateTimeOffset(6)),
                               $"{name.Replace('-', ' ').Replace('_', ' ')}\n{whole}",
                               new LiveRow(id, Convert.ToHexString((byte[])r.GetValue(7)), CopyKey(name, desc))));
        }
        return list;
    }

    private static List<(Doc Doc, string Text)> ReadBoard(BrainDb board, DateTime? asOfUtc, int commandSeconds)
    {
        using var c = board.Command(
            "SELECT Id, Owner, State, What, DoneWhen FROM oversight.Commitment WHERE State IN (N'open', N'doing', N'blocked') " +
            "AND (@asOf IS NULL OR RecordedAtUtc <= @asOf);", commandSeconds);
        c.Parameters.Add("@asOf", SqlDbType.DateTime2).Value = (object?)asOfUtc ?? DBNull.Value;
        using var r = c.ExecuteReader();
        string S(int i) => r.IsDBNull(i) ? "" : r.GetString(i);
        var list = new List<(Doc, string)>();
        while (r.Read())
            list.Add((new Doc($"board row {r.GetInt32(0)}", r.GetInt32(0), true, S(2), S(1), "", FirstSentence(S(3), 600), "", null), $"{S(3)}\n{S(4)}"));
        return list;
    }
}
