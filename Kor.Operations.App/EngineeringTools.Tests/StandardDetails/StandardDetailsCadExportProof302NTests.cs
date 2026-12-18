#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// THE PROOF of Export to CAD (#156958) in Revit: the app's own StandardDetailsSheetComposer.ExportCadAsync, with this PC's App.config
/// (the office AUTHORING file, MASTER and the bridge share \\KOR-302N\KorStandardDetails) and the KorStandards catalogue, exports ONE
/// detail (KOR_SD_CAD_PROOF_DETAIL, default KOR-D-01287) to a DWG in KOR_SD_CAD_PROOF_OUT (default this PC's temp). Skipped unless
/// KOR_SD_CAD_PROOF_302N=1. It writes no model and nothing in the database: it opens the authoring file on the Revit computer as Open
/// PDF does, and leaves it open as Open PDF does.
///
/// COVERS: the request sequence the app sends (written to the report with every reply, read from the outbox by the ids the client
/// queued), the setups the authoring file holds, and that the saved file is a DWG (its "AC10" header) of non-zero size.
/// DOES NOT COVER: the WPF button and save dialog (the same method is what they call), the DWG's layers (read separately through the
/// dwg2dxf route), a sheet (not exported from the app).
/// A same-class fault it would NOT catch: a DWG with the right header whose layers came from another setup.
/// </summary>
public sealed class StandardDetailsCadExportProof302NTests
{
    [ProofFact]
    public async Task One_detail_exports_to_a_finished_DWG_through_the_app_on_302N()
    {
        var detail = Environment.GetEnvironmentVariable("KOR_SD_CAD_PROOF_DETAIL") is { Length: > 0 } d ? d : "KOR-D-01287";
        var outDir = Environment.GetEnvironmentVariable("KOR_SD_CAD_PROOF_OUT") is { Length: > 0 } o ? o : Path.Combine(Path.GetTempPath(), "kor-sd-cad-proof");
        Directory.CreateDirectory(outDir);
        var saveTo = Path.Combine(outDir, StandardDetailsSheetComposer.CadFileName(detail, "proof"));
        if (File.Exists(saveTo)) File.Delete(saveTo);

        var config = AppConfig();
        // Row 10356: the MASTER path is the 302N proof copy (StandardDetailsPublishProof302NTests.ProofMaster), never the office MASTER:
        // the export takes the publish lock beside the MASTER path (AuthoringFile), and the office's live lock must not be written.
        var options = new StandardDetailsMasterPublishOptions(Setting(config, "StandardDetails.AuthoringPath"), ProofMaster,
            Setting(config, "StandardDetails.BridgeRoot"));
        Assert.True(options.IsConfigured);
        var sent = new List<(string Id, string Verb)>();
        var bridge = new DrafterBridgeClient(options.BridgeRoot, (id, verb) => { lock (sent) sent.Add((id, verb)); });
        var reader = new KorStandardsReadRepository(config.Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == "KorStandardsDb").Attribute("connectionString")!.Value);

        var report = new StringBuilder();
        report.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} export {detail} -> {saveTo}");
        report.AppendLine($"authoring {options.AuthoringPath}; bridge {options.BridgeRoot}");
        Exception? failed = null;
        var started = DateTime.Now;
        try
        {
            await new StandardDetailsSheetComposer(bridge, options).ExportCadAsync(detail, reader, saveTo, TimeSpan.FromMinutes(5));
        }
        catch (Exception ex)
        {
            failed = ex;
            report.AppendLine("STOPPED: " + ex.Message);
        }

        report.AppendLine($"took {(DateTime.Now - started).TotalSeconds:0.0} s");
        foreach (var (id, verb) in sent)
        {
            var reply = Path.Combine(options.BridgeRoot, "outbox", id + ".json");
            report.AppendLine($"-- {verb} {id}");
            report.AppendLine(File.Exists(reply) ? File.ReadAllText(reply) : "(no reply file)");
        }

        File.WriteAllText(Path.Combine(outDir, "proof-report.txt"), report.ToString());
        Assert.Null(failed);
        var bytes = File.ReadAllBytes(saveTo);
        Assert.True(bytes.Length > 1000, $"{saveTo} is {bytes.Length} bytes");
        Assert.Equal("AC10", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Contains(sent, x => x.Verb == "exportcad");
    }

    private const string ProofMaster = @"\\KOR-302N\C$\KOR.Drafter\tasks\sd-layout\proof\MASTER\KOR-Standard-Details-R24.rvt";

    private static XDocument AppConfig()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config"));
    }

    private static string Setting(XDocument config, string key)
        => config.Descendants("appSettings").Elements("add").Single(x => (string?)x.Attribute("key") == key).Attribute("value")!.Value;

    private sealed class ProofFactAttribute : FactAttribute
    {
        public ProofFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_SD_CAD_PROOF_302N") != "1")
                Skip = "Opens the office authoring file in Revit on KOR-302N and exports one detail to CAD; set KOR_SD_CAD_PROOF_302N=1 to run.";
        }
    }
}
