using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>A small file of one session beside the stored reviews. Several processes of a session run at once, so it is changed by one at a time and always written whole.</summary>
internal static class SessionFile
{
    internal static string Path_(string kind, string id) => Path.Combine(ReviewStore.Directory_(), kind + "-" + Regex.Replace(id, @"[^\w-]", "_", RegexOptions.None, TimeSpan.FromSeconds(1)) + ".json");

    /// <summary>Those of one kind whose id begins with <paramref name="id"/> and whose name ends with <paramref name="ending"/>.</summary>
    internal static string[] All(string kind, string id, string ending) =>
        Directory.Exists(ReviewStore.Directory_()) ? Directory.GetFiles(ReviewStore.Directory_(), Path.GetFileNameWithoutExtension(Path_(kind, id)) + "*" + ending) : [];

    /// <summary>What it holds; null = it is not there. One that is there and cannot be read, or holds half a text, throws <see cref="IOException"/>.</summary>
    internal static T? Read<T>(string path) where T : class
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(f) ?? throw new IOException($"{Path.GetFileName(path)} is empty");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is JsonException or UnauthorizedAccessException) { throw new IOException($"{Path.GetFileName(path)} cannot be read: {e.Message}", e); }
    }

    /// <summary>Read, changed and written while no other process can, so a late one never puts an old text back. <paramref name="change"/> gets null when there is none,
    /// and gives back null to leave it alone.</summary>
    /// <param name="overDamage">one that cannot be read is taken for none and written over; else it throws, and nothing of it is lost.</param>
    internal static void Change<T>(string path, Func<T?, T?> change, bool overDamage = false) where T : class
    {
        using var alone = Alone(path + ".lock");
        T? now;
        try { now = Read<T>(path); } catch (IOException) when (overDamage) { now = null; }
        if (change(now) is { } next) Write(path, next);
    }

    internal static void Write<T>(string path, T what)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, JsonSerializer.Serialize(what));
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); ; Thread.Sleep(20))
            try { File.Move(temp, path, overwrite: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && clock.Elapsed < TimeSpan.FromSeconds(2)) { }   // somebody reads it at this moment
            catch { File.Delete(temp); throw; }
    }

    private static FileStream Alone(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); ; Thread.Sleep(20))
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && clock.Elapsed < TimeSpan.FromSeconds(3)) { }
    }
}
