#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Data.Deltek;
using Kor.Opportunities.Core.Deltek;
using Kor.Opportunities.Data.Crm;
using Kor.Opportunities.Worker.Options;
using Kor.Opportunities.Worker.Services;
using Microsoft.Extensions.Logging;
using Moq;
using Quartz;
using Xunit;

namespace Kor.Operations.App.Tests.BusinessDevelopment;

/// <summary>
/// Board row 2462 (29 Nov 2026): the staff directory kept people who had LEFT as active, so email
/// addressed from it could reach former employees. Two causes, both checked here: the Deltek read
/// took everyone in EMMain with an email, and the morning sync never set a row inactive.
///
/// Covers:
///  - BdStaffDirectorySyncJob: after a non-empty active read, an active 'deltek:emmain' row whose
///    StaffKey and Mailbox are not in the read is deactivated; a person still in the read is not;
///    an EMPTY read and a FAILED read deactivate nobody; rows of any other Source are never passed
///    to the store; the count and the StaffKeys are logged; a failed directory read deactivates nobody.
///  - The TEXT of the accessor's query (active = an EMCompany row with Status 'A', no fallback) and
///    of the store's deactivation statement (Source and IsActive are in its WHERE).
/// Does NOT cover: any SQL actually run - not against Deltek, not against KorOpportunitiesDb. The
/// store is a mock, so SqlBdStaffDirectory.DeactivateAsync's parameters, the table's collation and
/// the upsert that re-activates a returning person are not exercised; nor is the Quartz schedule.
/// A same-class fault it would miss: Deltek marking a leaver's EMCompany row 'A' (the read then
/// returns them and nothing here can know), and a 'deltek:firstname-match' row that bridges a first
/// name to a leaver's mailbox - another Source, so deliberately left alone by the deactivation.
/// </summary>
public sealed class BdStaffDirectorySyncJobTests
{
    private const string EmMain = "deltek:emmain";

    private static DeltekStaffRow Person(string first, string last, string email) => new("E-" + first, first, last, email);

    // The directory as read live 29 Nov, in miniature: active EMMain rows for a current person and
    // for a leaver, and rows other sources own (one of them active, with a mailbox not in Deltek).
    private static List<BdStaffRow> Directory() => new()
    {
        new BdStaffRow(1, "conor@example.test", "conor@example.test", "Conor Murtagh", true, EmMain),
        new BdStaffRow(2, "pleaver@example.test", "pleaver@example.test", "Pat Leaver", true, EmMain),
        new BdStaffRow(3, "gone@example.test", "gone@example.test", "Long Gone", false, EmMain),          // already inactive
        new BdStaffRow(4, "Jim", "jim@example.test", "John Markulin", true, "ian-verified"),
        new BdStaffRow(5, "Omar", "old@example.test", "Omar Alcazar Pastrana", true, "deltek:firstname-match"),
        new BdStaffRow(6, "outside@example.test", "outside@example.test", null, true, "engagement:self"),
    };

    private sealed class Harness
    {
        public Mock<IKorStaffDirectoryAccessor> Accessor { get; } = new();
        public Mock<IBdStaffDirectory> Store { get; } = new();
        public List<(string Key, string Source)> Deactivated { get; } = new();
        public List<(LogLevel Level, string Message)> Log { get; } = new();

        public Harness(List<BdStaffRow> directory)
        {
            Store.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(directory);
            Store.Setup(s => s.DeactivateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((k, src, _) => Deactivated.Add((k, src)))
                .ReturnsAsync(true);
        }

        public async Task RunAsync()
        {
            var logger = new Mock<ILogger<BdStaffDirectorySyncJob>>();
            logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
            logger.Setup(l => l.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception?>(), (Func<It.IsAnyType, Exception?, string>)It.IsAny<object>()))
                .Callback(new InvocationAction(i => Log.Add(((LogLevel)i.Arguments[0], i.Arguments[2].ToString() ?? ""))));
            var context = new Mock<IJobExecutionContext>();
            context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
            var job = new BdStaffDirectorySyncJob(Accessor.Object, Store.Object,
                Microsoft.Extensions.Options.Options.Create(new OpportunitiesWorkerOptions { BdStaffDirectorySyncEnabled = true }),
                logger.Object);
            await job.Execute(context.Object);
        }
    }

    [Fact]
    public async Task ALeaverNotInTheActiveRead_IsDeactivated_AndNobodyElseIs()
    {
        var h = new Harness(Directory());
        h.Accessor.Setup(a => a.GetActiveStaffAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DeltekStaffRow> { Person("Conor", "Murtagh", " CONOR@example.test ") });   // case and spaces differ

        await h.RunAsync();

        // Exactly one row: the active EMMain row of the person no longer in the read. Not Conor (still
        // active, matched whatever the case), not the already-inactive row, not any other Source.
        Assert.Equal(new[] { ("pleaver@example.test", EmMain) }, h.Deactivated);
        // The active person is still upserted active, as before.
        h.Store.Verify(s => s.UpsertAsync("CONOR@example.test", "CONOR@example.test", "Conor Murtagh", true, EmMain, It.IsAny<CancellationToken>()), Times.Once);
        // Logged: how many, and who.
        Assert.Contains(h.Log, l => l.Level == LogLevel.Information
            && l.Message.Contains("deactivated 1 directory row(s)", StringComparison.Ordinal)
            && l.Message.Contains("pleaver@example.test", StringComparison.Ordinal));
        Assert.Contains(h.Log, l => l.Message.Contains("deactivated=1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RowsOfAnyOtherSource_AreNeverDeactivated_EvenWhenNobodyInTheDirectoryIsInTheRead()
    {
        var h = new Harness(Directory());
        h.Accessor.Setup(a => a.GetActiveStaffAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DeltekStaffRow> { Person("New", "Starter", "new@example.test") });

        await h.RunAsync();

        // Both active EMMain rows go; 'ian-verified', 'deltek:firstname-match' and 'engagement:self' are
        // active, absent from the read, and untouched.
        Assert.Equal(new[] { "conor@example.test", "pleaver@example.test" }, h.Deactivated.Select(d => d.Key));
        Assert.All(h.Deactivated, d => Assert.Equal(EmMain, d.Source));
        h.Store.Verify(s => s.DeactivateAsync(It.IsAny<string>(), It.Is<string>(src => src != EmMain), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AnEmptyRead_DeactivatesNobody()
    {
        var h = new Harness(Directory());
        h.Accessor.Setup(a => a.GetActiveStaffAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<DeltekStaffRow>());

        await h.RunAsync();

        Assert.Empty(h.Deactivated);
        h.Store.Verify(s => s.DeactivateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Contains(h.Log, l => l.Level == LogLevel.Warning && l.Message.Contains("returned nobody", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFailedRead_DeactivatesNobody_AndWritesNothing()
    {
        var h = new Harness(Directory());
        h.Accessor.Setup(a => a.GetActiveStaffAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Invalid object name 'EMCompany'."));

        await h.RunAsync();   // the job swallows it: the directory is left as-is

        Assert.Empty(h.Deactivated);
        h.Store.Verify(s => s.DeactivateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        h.Store.Verify(s => s.UpsertAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Contains(h.Log, l => l.Level == LogLevel.Warning && l.Message.Contains("directory left as-is", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFailedDirectoryRead_DeactivatesNobody()
    {
        var h = new Harness(Directory());
        h.Store.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("no database"));
        h.Accessor.Setup(a => a.GetActiveStaffAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DeltekStaffRow> { Person("Conor", "Murtagh", "conor@example.test") });

        await h.RunAsync();

        Assert.Empty(h.Deactivated);
    }

    /// <summary>The accessor's query, as text: active is an EMCompany row with Status 'A', applied
    /// unconditionally. The old query filtered EMMain.Status only "if the column exists" and otherwise
    /// returned everyone; nothing of that may come back.</summary>
    [Fact]
    public void TheDeltekRead_TakesOnlyEmployeesWithAnActiveEmCompanyRow_AndHasNoFallback()
    {
        var sql = DeltekKorStaffDirectoryAccessor.ActiveStaffSql("CAT");

        Assert.Contains("FROM   [CAT].dbo.EMMain m", sql, StringComparison.Ordinal);
        Assert.Contains("EXISTS (SELECT 1", sql, StringComparison.Ordinal);
        Assert.Contains("[CAT].dbo.EMCompany ec", sql, StringComparison.Ordinal);
        Assert.Contains("ec.Employee = m.Employee", sql, StringComparison.Ordinal);
        Assert.Contains("UPPER(LTRIM(RTRIM(ec.Status))) = 'A'", sql, StringComparison.Ordinal);
        Assert.Contains("m.EMail IS NOT NULL", sql, StringComparison.Ordinal);       // the contract: people with an email
        Assert.DoesNotContain("m.Status", sql, StringComparison.Ordinal);            // EMMain has no usable status
        Assert.DoesNotContain("COALESCE", sql, StringComparison.OrdinalIgnoreCase);  // no EMCompany row is NOT active

        // No capability detection left in the class: the test cannot be skipped at run time.
        var source = System.IO.File.ReadAllText(RepoFile("Kor.Operations.Data", "Deltek", "DeltekKorStaffDirectoryAccessor.cs"));
        Assert.DoesNotContain("INFORMATION_SCHEMA", source, StringComparison.Ordinal);
        Assert.DoesNotContain("LoadColumnSet", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDeactivation_IsLimitedToItsSourceAndToActiveRows_InTheStatementItself()
    {
        var sql = SqlBdStaffDirectory.DeactivateSql;
        Assert.Contains("UPDATE opportunities.BdStaff", sql, StringComparison.Ordinal);
        Assert.Contains("IsActive     = 0", sql, StringComparison.Ordinal);
        Assert.Contains("WHERE StaffKey = @k AND Source = @source AND IsActive = 1;", sql, StringComparison.Ordinal);
        Assert.Equal("deltek:emmain", BdStaffDirectorySyncJob.EmMainSource);
    }

    private static string RepoFile(params string[] parts)
        => System.IO.Path.Combine(new[] { BdDirectorBuildersRegressionTests.RepoRoot() }.Concat(parts).ToArray());
}
