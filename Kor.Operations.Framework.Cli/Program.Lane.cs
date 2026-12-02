using System.Diagnostics;
using System.Runtime.InteropServices;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Lanes;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    // Covers CLI wiring and the launching parent's Windows PID. Does not launch a process or change hooks.
    // Same-class miss: the parent exits and Windows reuses its PID; the recorded number is not a durable identity.
    private static int LaneVerb(string[] args, TextWriter output, TextWriter error, BrainDb? board)
    {
        var command = args.Skip(1).Where(a => a != "--hook").ToArray();
        return new LaneCommand(board is null ? null : new SqlLaneStore(board)).Run(
            command, output, error, BrainStore.CurrentSession(),
            command.FirstOrDefault() == "start" && !command.Contains("--help") ? LaneCallerPid() : 0, Environment.MachineName);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LaneProcessInfo
    {
        public IntPtr ExitStatus, PebBaseAddress, AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, ref LaneProcessInfo info,
        int length, out int returnedLength);

    private static int LaneCallerPid()
    {
        using var process = Process.GetCurrentProcess();
        var info = new LaneProcessInfo();
        var status = NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<LaneProcessInfo>(), out _);
        if (status != 0) throw new InvalidOperationException($"could not read lane caller PID (NTSTATUS {status:X8})");
        return checked((int)info.InheritedFromUniqueProcessId.ToInt64());
    }
}
