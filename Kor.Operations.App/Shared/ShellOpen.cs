#nullable enable
using System.Diagnostics;

namespace Kor.Operations.Shared;

/// <summary>
/// Opens a file or folder in its Windows default program (Excel for .xlsx, Explorer for a folder).
/// The one place for Process.Start with UseShellExecute=true. Used by the PM Tools exports (row 2441);
/// the app still has inline copies elsewhere that can move here.
/// </summary>
public static class ShellOpen
{
    /// <summary>Throws what Process.Start throws (e.g. Win32Exception when no program is registered).</summary>
    public static void Path(string path)
        => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
}
