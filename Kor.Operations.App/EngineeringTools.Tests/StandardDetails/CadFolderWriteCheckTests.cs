#nullable enable
using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// #156977 (Ian 18 Dec): Export to CAD only on a PC that can write the Revit computer's export folder, checked once when the window
/// opens. BridgeRoot points at temp folders here - one writable, one this user may not write - never the live share.
/// COVERS: a writable folder answers true and leaves no probe file behind; a folder this user is denied writing in answers false; a
/// check that does not answer in time answers false (hidden); no bridge root answers false; the button rule hides Export to CAD
/// whenever the check said not writable.
/// DOES NOT COVER: the live share's own permissions (a release check: a drafter with no write access sees no Export to CAD); the
/// window's wiring of the check to the button (read in StandardDetailsWindow.Loaded / CheckCadFolderOnceAsync, not driven here).
/// A same-class fault it would NOT catch: a share that accepts the probe file but refuses the larger DWG later (the export's own
/// refusal still says so in words).
/// </summary>
public sealed class CadFolderWriteCheckTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kor-cad-write-" + Guid.NewGuid().ToString("N"));
    private FileSystemAccessRule? _deny;

    [Fact]
    public async Task A_writable_bridge_folder_answers_true_and_keeps_no_probe_file()
    {
        Directory.CreateDirectory(_root);

        Assert.True(await StandardDetailsSheetComposer.CanWriteCadFolderAsync(_root, TimeSpan.FromSeconds(10)));
        Assert.Empty(Directory.GetFiles(StandardDetailsSheetComposer.CadExportFolder(_root)));
    }

    [Fact]
    public async Task A_bridge_folder_this_user_may_not_write_answers_false()
    {
        var folder = StandardDetailsSheetComposer.CadExportFolder(_root);
        Directory.CreateDirectory(folder);
        _deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories | FileSystemRights.WriteData,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
        var acl = new DirectoryInfo(folder).GetAccessControl();
        acl.AddAccessRule(_deny);
        new DirectoryInfo(folder).SetAccessControl(acl);

        Assert.False(await StandardDetailsSheetComposer.CanWriteCadFolderAsync(_root, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task A_check_that_does_not_answer_in_time_is_unknown_and_hides_the_button()
    {
        Assert.False(await StandardDetailsSheetComposer.WithinAsync(() => { System.Threading.Thread.Sleep(2000); return true; }, TimeSpan.FromMilliseconds(100)));
        Assert.True(await StandardDetailsSheetComposer.WithinAsync(() => true, TimeSpan.FromSeconds(5)));
        Assert.False(await StandardDetailsSheetComposer.WithinAsync(() => throw new IOException("share gone"), TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task No_bridge_root_is_not_writable(string? root)
        => Assert.False(await StandardDetailsSheetComposer.CanWriteCadFolderAsync(root, TimeSpan.FromSeconds(5)));

    [Fact]
    public void Export_to_CAD_is_hidden_where_the_folder_is_not_writable_and_shown_where_it_is()
    {
        Assert.True(StandardDetailsWindow.ShowsExportCad(true, true, @"\\KOR-302N\KorStandardDetails", cadFolderWritable: true));
        Assert.False(StandardDetailsWindow.ShowsExportCad(true, true, @"\\KOR-302N\KorStandardDetails", cadFolderWritable: false));
    }

    public void Dispose()
    {
        try
        {
            var folder = StandardDetailsSheetComposer.CadExportFolder(_root);
            if (_deny is not null && Directory.Exists(folder))
            {
                var acl = new DirectoryInfo(folder).GetAccessControl();
                acl.RemoveAccessRule(_deny);
                new DirectoryInfo(folder).SetAccessControl(acl);
            }

            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        // silent-catch OK: best-effort test cleanup; a temp folder left behind is not a test failure
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temp folder left behind is not a test failure
        }
    }
}
