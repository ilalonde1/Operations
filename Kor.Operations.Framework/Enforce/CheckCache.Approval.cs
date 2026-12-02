using System.Globalization;
using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

public static partial class CheckCache
{
    // The capture hook needs only an offset. Deserializing RoleSnapshot builds reflection metadata for the
    // entire role/check graph in every fresh process. Keep the same file/schema without that cold-start cost.
    internal static ApprovalStore.Scan? LoadApprovalScan(string dir, string session)
    {
        using var doc = ReadApprovalCache(dir, session);
        if (doc is null) return null;
        try
        {
            if (!doc.RootElement.TryGetProperty("ApprovalScan", out var scan) || scan.ValueKind != JsonValueKind.Object
                || !scan.TryGetProperty("Transcript", out var path) || path.GetString() is not { } transcript
                || !scan.TryGetProperty("Length", out var length) || length.GetInt64() < 0
                || !scan.TryGetProperty("LastWriteUtc", out var write)
                || !scan.TryGetProperty("TailHash", out var hash) || hash.GetString() is not { } tailHash) return null;
            var line = scan.TryGetProperty("Line", out var number) ? number.GetInt32() : 0;
            return line < 0 ? null : new(transcript, length.GetInt64(), write.GetDateTime(), line, tailHash);
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException) { return null; }
    }

    private static JsonDocument? ReadApprovalCache(string dir, string session)
    {
        try
        {
            var doc = JsonDocument.Parse(File.ReadAllBytes(RolePath(dir, session)));
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void SaveApprovalScan(string dir, string session, ApprovalStore.Scan scan)
    {
        try
        {
            // Reload immediately before saving, as SaveRole's caller did, so a role refresh is retained.
            using var doc = ReadApprovalCache(dir, session);
            Directory.CreateDirectory(dir);
            var path = RolePath(dir, session);
            var tmp = path + "." + Environment.ProcessId + ".tmp";
            // Copy validated JSON verbatim, and format just the checkpoint's primitive fields. Reusing the
            // already-escaped path keeps the JSON writer/encoder's cold initialization off ordinary appends.
            var json = new StringBuilder("{");
            if (doc is not null)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                    if (property.Name is not ("ApprovalScan" or "Checks")) json.Append(property.ToString()).Append(',');
            }
            else json.Append("\"ReadAtUtc\":\"0001-01-01T00:00:00+00:00\",\"Role\":null,\"StartFolder\":null,");
            var pathJson = doc is not null && doc.RootElement.TryGetProperty("ApprovalScan", out var old)
                && old.ValueKind == JsonValueKind.Object && old.TryGetProperty("Transcript", out var previous)
                && previous.ValueKind == JsonValueKind.String && previous.GetString() == scan.Transcript
                ? previous.GetRawText() : Quote(scan.Transcript);
            json.Append("\"Checks\":null,\"ApprovalScan\":{\"Transcript\":").Append(pathJson)
                .Append(",\"Length\":").Append(scan.Length.ToString(CultureInfo.InvariantCulture))
                .Append(",\"LastWriteUtc\":\"").Append(scan.LastWriteUtc.ToString("O", CultureInfo.InvariantCulture))
                .Append("\",\"Line\":").Append(scan.Line.ToString(CultureInfo.InvariantCulture))
                .Append(",\"TailHash\":").Append(Quote(scan.TailHash)).Append("}}");
            var bytes = Encoding.UTF8.GetBytes(json.ToString());
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* same convenience-cache policy */ }
    }

    private static string Quote(string? text)
    {
        if (text is null) return "null";
        // The generated hex digest needs no escaping. Strings needing escapes still use the JSON encoder.
        foreach (var c in text)
            if (c is < ' ' or > '~' or '\\' or '"') return "\"" + JsonEncodedText.Encode(text) + "\"";
        return "\"" + text + "\"";
    }
}
