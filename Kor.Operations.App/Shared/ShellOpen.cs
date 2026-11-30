#nullable enable
using System.Diagnostics;

namespace Kor.Operations.Shared;

/// <summary>
/// Opens a file, folder or URL in its Windows default program (Excel for .xlsx, Explorer for a folder,
/// the browser for a link), or runs Explorer with arguments. The one place in the app for Process.Start
/// with UseShellExecute=true: <c>ShellOpenGuardTests</c> fails on any other copy under Kor.Operations.App,
/// except NetworkOps\KorRemoteWindow.cs (the NetworkOps lead's; it builds an Edge-or-URL start info).
/// </summary>
public static class ShellOpen
{
    /// <summary>Throws what Process.Start throws (e.g. Win32Exception when no program is registered).</summary>
    public static void Path(string path)
        => Process.Start(PathStartInfo(path))?.Dispose();

    /// <summary>
    /// Runs explorer.exe with <paramref name="arguments"/> as written, e.g. <c>"\"folder\""</c> or
    /// <c>"/select,\"file\""</c>. The caller quotes. Throws what Process.Start throws.
    /// </summary>
    public static void Explorer(string arguments)
        => Process.Start(ExplorerStartInfo(arguments))?.Dispose();

    internal static ProcessStartInfo PathStartInfo(string path)
        => new(path) { UseShellExecute = true };

    internal static ProcessStartInfo ExplorerStartInfo(string arguments)
        => new("explorer.exe", arguments) { UseShellExecute = true };
}
