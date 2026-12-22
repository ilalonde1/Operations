#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Kor.Operations.Mcp.Audit;
using ModelContextProtocol.Server;

namespace Kor.Operations.Mcp.Tools;

/// <summary>
/// The answer to "what is our WIP": KOR has no such figure (finding 3, row 10464). Reads nothing from Deltek and returns no
/// amount; it names the tools that answer the nearest real questions. The name stays so that the question is answered here
/// and not with an ad-hoc query.
/// </summary>
[McpServerToolType]
public sealed class WipTool
{
    private readonly AuditLogger _audit;

    public WipTool(AuditLogger audit)
    {
        _audit = audit;
    }

    [McpServerTool(Name = "get_wip")]
    [Description(
        "Answers 'WIP', 'work in progress', 'earned but not billed', 'unbilled revenue' and 'overbilled' questions. KOR HAS NO " +
        "WIP FIGURE: KOR does not use Deltek's revenue recognition, so PRSummaryMain.Revenue is only a copy of Billed (equal on " +
        "46,017 of 46,025 client rows), and neither the gap between them nor the Unbilled column is work done and not invoiced. " +
        "Say so. The tool returns that answer and no amount. For the fee left to bill use get_backlog; for invoices not paid " +
        "use get_ar.")]
    public Task<string> GetWipAsync(CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var answer = JsonSerializer.Serialize(new
        {
            answer = "KOR has no WIP, earned but unbilled or overbilled figure, so no amount is returned.",
            why = "KOR does not use Deltek's revenue recognition: Deltek's Revenue is only a copy of what was billed, so what is " +
                "left between the two is not work done and not invoiced.",
            feeLeftToBill = "Use get_backlog: total fee less invoices.",
            invoicesNotPaid = "Use get_ar.",
            durationMs = (int)sw.ElapsedMilliseconds,
        });
        _ = _audit.WriteAsync(new AuditEntry(
            UserUpn: null,
            ClientApp: null,
            ToolName: "get_wip",
            InputJson: "{}",
            ResultStatus: "Ok",
            DurationMs: (int)sw.ElapsedMilliseconds,
            ErrorMessage: null), CancellationToken.None);
        return Task.FromResult(answer);
    }
}
