#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// ONE temporary job detail set for proving KOR.Drafter rows 9667 (the KOR Details palette's "This project's details") and 9668
/// (the Virtual Drafter's covers placing a job's set) on KOR-302N, 8 Dec 2026 - made and retired the app's way, through
/// KorStandardsPromoterRepository (detail.SaveProjectSet / SaveProjectSheet / RetireProjectSet as the promoter login). It WRITES
/// KorStandards and is never part of a normal run: each fact is skipped unless its own variable is set.
///   KOR_PROJECTSET_PROOF_CREATE=&lt;job number&gt;   create "TEST rows 9667/9668 - retire after" for that job: one sheet S9.01 of the
///                                              Arch E title block's size (1219.2 x 914.4 mm, the size the office Arch E sheets
///                                              are stored at, set 1011), three approved details with short instructions, each with
///                                              its occurrence in KOR-Standard-Details-R24.rvt as set 1011 has it; prints the set id.
///                                              Refuses, creating nothing, while a live set of that name exists for the job.
///   KOR_PROJECTSET_PROOF_RETIRE=&lt;set id&gt; and KOR_PROJECTSET_PROOF_JOB=&lt;job number&gt;   read the set first and retire it only if
///                                              it is a live job set of that job named as above (the procedure refuses a reason
///                                              under 20 characters).
/// COVERS: the save and the retire reach the database through the app's own repository and come back ok, and the set reads
/// back through detail.vw_ProjectSetDetails with three placements in order. DOES NOT COVER: the palette or the drafter (they are
/// proven in Revit), any check that the job's title block really is Arch E. A same-class fault it would NOT catch: a detail that
/// is approved and has an occurrence in the office file but whose view the job run cannot copy (a copyview refusal shows only in
/// Revit).
/// </summary>
public sealed class ProjectSetProof9667Tests
{
    private readonly ITestOutputHelper _out;
    public ProjectSetProof9667Tests(ITestOutputHelper output) => _out = output;

    private const string SetName = "TEST rows 9667/9668 - retire after";
    private const string ChangedBy = "rows 9667/9668 proof (kor-drafter-37 helper, 8 Dec 2026)";

    [ProofFact("KOR_PROJECTSET_PROOF_CREATE")]
    public async Task Create_the_temporary_job_set()
    {
        var job = Environment.GetEnvironmentVariable("KOR_PROJECTSET_PROOF_CREATE")!.Trim();
        // review 4932: a variable left set in a shell must not make a second TEST set on the next full run - refuse while one is live
        var live = (await new KorStandardsReadRepository(Conn("KorStandardsDb")).LoadProjectSetsAsync(job, "job")).Where(s => s.Name == SetName).ToArray();
        Assert.True(live.Length == 0, $"a live '{SetName}' set already exists for {job} (id {string.Join(", ", live.Select(s => s.Id))}): retire it first, nothing created");
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        // From office set 1011 (Concrete tower - E, Arch E sheets): number, size, scale, viewport type and occurrence as stored there.
        ProjectPlacementPayload P(string number, decimal left, decimal top, decimal w, decimal h, string instruction, string occurrence) =>
            new(number, left, top, w, h, instruction, Guid.Parse(occurrence), 96, null, null, null, "## - Detail Title - Scale By Parameter");
        var placements = new[]
        {
            P("KOR-D-01300", 40m, 40m, 178.98m, 133.07m, "TEST 1 of 3: column footing - use the schedule's pad sizes.", "AB157C85-64D1-F111-BB5A-0050568BEDB1"),
            P("KOR-D-01380", 260m, 40m, 170.91m, 88.45m, "TEST 2 of 3: offset column - at the podium transfer only.", "62167C85-64D1-F111-BB5A-0050568BEDB1"),
            P("KOR-D-01403", 480m, 40m, 198.43m, 101.38m, "TEST 3 of 3: pour joints - locate with the contractor.", "9B167C85-64D1-F111-BB5A-0050568BEDB1"),
        };
        var r = await promoter.SaveSetAndSheetAsync(
            new ProjectSetSave(null, job, SetName, "TEST set for rows 9667/9668 on KOR-302N; retire after the proof.", "job"), null,
            new ProjectSheetSave(null, "TEST PROJECT DETAILS", "S9.01", 1219.2, 914.4, placements), ChangedBy);
        Assert.True(r.Ok, r.Message);
        _out.WriteLine($"SET ID {r.ProjectSetId} sheet {r.ProjectSheetId} job {job}: {r.Message}");

        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var sets = await reader.LoadProjectSetsAsync(job, "job");
        Assert.Contains(sets, s => s.Id == r.ProjectSetId);
        var content = await reader.LoadProjectSetContentAsync(r.ProjectSetId!.Value);
        Assert.Equal(new[] { "KOR-D-01300", "KOR-D-01380", "KOR-D-01403" }, content.Placements.Select(p => p.DetailNumber).ToArray());
    }

    [ProofFact("KOR_PROJECTSET_PROOF_RETIRE")]
    public async Task Retire_the_temporary_job_set()
    {
        var id = int.Parse(Environment.GetEnvironmentVariable("KOR_PROJECTSET_PROOF_RETIRE")!.Trim(), System.Globalization.CultureInfo.InvariantCulture);
        // review 4932: retire ONLY the TEST set - the id must be a live job set of KOR_PROJECTSET_PROOF_JOB named SetName, read first
        var job = (Environment.GetEnvironmentVariable("KOR_PROJECTSET_PROOF_JOB") ?? "").Trim();
        Assert.False(job.Length == 0, "set KOR_PROJECTSET_PROOF_JOB to the TEST set's job number: the set is read before it is retired");
        var target = (await new KorStandardsReadRepository(Conn("KorStandardsDb")).LoadProjectSetsAsync(job, "job")).SingleOrDefault(s => s.Id == id);
        Assert.True(target is not null, $"set {id} is not a live job set of {job}: nothing retired");
        Assert.True(target!.Name == SetName && target.Owner == "job" && target.JobNumber == job,
            $"set {id} is '{target.Name}' ({target.Owner} {target.JobNumber}), not the TEST set '{SetName}': nothing retired");
        _out.WriteLine($"READ set {target.Id} '{target.Name}' {target.Owner} {target.JobNumber}, {target.SheetCount} sheet(s)");
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        var r = await promoter.RetireProjectSetAsync(id,
            "Rows 9667/9668 proof on KOR-302N done (8 Dec 2026); temporary TEST set retired as planned.", ChangedBy);
        Assert.True(r.ok, r.message);
        _out.WriteLine($"RETIRED set {id}: {r.message}");
    }

    private static string Conn(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }

    private sealed class ProofFactAttribute : FactAttribute
    {
        public ProofFactAttribute(string variable)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
                Skip = $"Writes KorStandards (a temporary job detail set for rows 9667/9668); set {variable} to run.";
        }
    }
}
