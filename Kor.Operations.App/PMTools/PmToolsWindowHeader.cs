#nullable enable
using System;
using System.Threading.Tasks;
using Kor.Operations.Controls;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// D16 (row 2451): the PM Tools windows' header load, in one place (it was copied in
    /// WorkloadMeetingWindow and PmCapacityWindow). The header's display name is the
    /// "My Projects" filter's user; a failed load leaves that filter empty, so it is logged.
    /// </summary>
    internal static class PmToolsWindowHeader
    {
        internal static async Task ApplyAsync(KorHeader header, PmToolsViewModel vm, string windowName)
        {
            try
            {
                await global::Kor.Operations.HeaderLoader.ApplyAsync(header);
                vm.CurrentUserName = header.UserDisplayName ?? "";
            }
            catch (Exception ex)
            {
                vm.CurrentUserName = "";
                Serilog.Log.Warning(ex, "{Window}: header load failed; CurrentUserName unavailable - the 'My Projects' filter will be empty.", windowName);
            }
        }
    }
}
