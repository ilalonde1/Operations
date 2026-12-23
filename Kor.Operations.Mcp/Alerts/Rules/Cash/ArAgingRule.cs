using Kor.Operations.Mcp.Options;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Kor.Operations.Mcp.Alerts.Rules.Cash;

public sealed class ArAgingRule : IAlertRule
{
    public string RuleId => "ar-aging";
    public AlertSection Section => AlertSection.CashAndFinancials;

    private readonly IOptions<McpOptions> _options;
    private readonly ILogger<ArAgingRule> _logger;

    public ArAgingRule(IOptions<McpOptions> options, ILogger<ArAgingRule> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task<IReadOnlyList<RichAlert>> RunAsync(CancellationToken ct)
    {
        // SQL validated 2026-05-08 against KOR's live Deltek linked server.
        // Returns invoices >= $25K outstanding AND >90 days past InvoiceDate, plus the
        // contextualizing data we need to build a dense alert: friendly client name,
        // PM owner, and the client's broader AR posture (other open invoices + how
        // much of their AR is itself >90d).
        //
        // Notes for future maintainers:
        //   * The client master table in this Deltek install is `CL` (NOT ClientInfo).
        //     CL has inconsistent column-nullability metadata under MSDASQL, so we
        //     read it via OPENQUERY which forces a stable shape on the provider side.
        //   * AR rows hold WBS phase shares; sum their balances per (WBS1, Invoice).
        //   * DueDate is intentionally ignored (often NULL in KOR's data).
        const string sql = @"
            WITH ARDeduped AS (
                SELECT
                    WBS1, Invoice,
                    MAX(ClientID)                 AS ClientID,
                    MAX(InvoiceDate)              AS InvoiceDate,
                    SUM(InvBalanceSourceCurrency) AS OutstandingBalance
                FROM [DELTEK_VP].[C0000052267P_1_KOR00000000].dbo.AR
                GROUP BY WBS1, Invoice
            ),
            InvoiceAmounts AS (
                -- OPENQUERY: grouped once on the Deltek side (see OpenAr).
                SELECT WBS1, Invoice, Currency, OriginalAmount
                FROM OPENQUERY([DELTEK_VP], 'SELECT WBS1, Invoice, MAX(TransactionCurrencyCode) AS Currency, ABS(SUM(Amount)) AS OriginalAmount
                                             FROM C0000052267P_1_KOR00000000.dbo.LedgerAR WHERE TransType = ''IN'' GROUP BY WBS1, Invoice')
            ),
            OpenAr AS (
                -- Every open invoice that is not on a non-Resolved collections case, with its client's own totals beside it,
                -- so the alert body can say 'pattern across the relationship' vs 'one-off'. The totals are PER CURRENCY:
                -- balances are in the invoice currency, and a client's CAD and USD invoices were added into one figure.
                -- An invoice with no client stands alone. Measured live 21 Dec (without the two Mcp tables): 6 s; the first
                -- version, with LedgerAR joined by its four-part name, passed 120 s against the 60 s limit below.
                -- D106 (Codex 20 Dec): one NOT EXISTS against non-Resolved links. A LEFT JOIN let a resolved link pass an
                -- invoice that is also on an open case, and repeated its balance once per link.
                SELECT
                    a.WBS1, a.Invoice, a.ClientID, a.InvoiceDate, a.OutstandingBalance,
                    ia.Currency, ia.OriginalAmount,
                    COUNT(*)                     OVER (PARTITION BY k.ClientKey, ISNULL(ia.Currency, '')) AS ClientOpenInvoiceCount,
                    SUM(a.OutstandingBalance)    OVER (PARTITION BY k.ClientKey, ISNULL(ia.Currency, '')) AS ClientTotalOutstanding,
                    SUM(CASE WHEN DATEDIFF(DAY, a.InvoiceDate, @Today) > 90
                             THEN a.OutstandingBalance ELSE 0 END)
                                                 OVER (PARTITION BY k.ClientKey, ISNULL(ia.Currency, '')) AS ClientOver90Outstanding
                FROM ARDeduped a
                LEFT JOIN InvoiceAmounts ia
                    ON a.WBS1 = ia.WBS1 AND a.Invoice = ia.Invoice
                CROSS APPLY (SELECT ISNULL(a.ClientID, CONCAT(a.WBS1, '|', a.Invoice)) AS ClientKey) k
                WHERE a.OutstandingBalance > 0
                  AND NOT EXISTS (
                      SELECT 1 FROM Mcp.CollectionsCaseInvoice cci
                      INNER JOIN Mcp.CollectionsCase cc ON cc.Id = cci.CaseId
                      WHERE cci.WBS1 = a.WBS1 AND cci.InvoiceNumber = a.Invoice
                        AND cc.Status <> N'Resolved')
            ),
            Clients AS (
                -- CL has metadata-shape issues with 4-part naming; OPENQUERY
                -- materializes a stable shape on the OLE-DB provider side.
                SELECT ClientID, Name
                FROM OPENQUERY([DELTEK_VP], 'SELECT ClientID, Name FROM C0000052267P_1_KOR00000000.dbo.CL')
            )
            SELECT
                a.Invoice                                         AS InvoiceNumber,
                a.WBS1                                            AS WBS1,
                pr.Name                                           AS ProjectName,
                a.ClientID                                        AS ClientID,
                cl.Name                                           AS ClientName,
                pr.ProjMgr                                        AS PmEmployeeId,
                LTRIM(RTRIM(em.FirstName + ' ' + em.LastName))    AS PmName,
                a.Currency                                        AS Currency,
                a.OriginalAmount                                  AS OriginalAmount,
                a.OutstandingBalance                              AS OutstandingBalance,
                CONVERT(DATE, a.InvoiceDate)                      AS InvoiceDate,
                DATEDIFF(DAY, a.InvoiceDate, @Today)           AS DaysOutstanding,
                a.ClientOpenInvoiceCount,
                a.ClientTotalOutstanding,
                a.ClientOver90Outstanding
            FROM OpenAr a
            LEFT JOIN [DELTEK_VP].[C0000052267P_1_KOR00000000].dbo.PR pr
                ON a.WBS1 = pr.WBS1 AND LTRIM(RTRIM(pr.WBS2)) = '' AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
            LEFT JOIN Clients cl
                ON cl.ClientID = a.ClientID
            LEFT JOIN [DELTEK_VP].[C0000052267P_1_KOR00000000].dbo.EMMain em
                ON em.Employee = pr.ProjMgr
            WHERE a.OutstandingBalance >= 25000
              AND DATEDIFF(DAY, a.InvoiceDate, @Today) > 90
            ORDER BY a.InvoiceDate ASC;";

        var alerts = new List<RichAlert>();
        try
        {
            await using var cn = new SqlConnection(_options.Value.SqlConnectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new SqlCommand(sql, cn) { CommandTimeout = 60 };
            // Round 3, C2: today is this server's local date, passed in; the SQL does not ask its database server for it.
            cmd.Parameters.Add("@Today", System.Data.SqlDbType.Date).Value = DateTime.Today;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var invoice    = reader["InvoiceNumber"]?.ToString() ?? "";
                var wbs1       = reader["WBS1"]?.ToString() ?? "";
                var projName   = reader["ProjectName"]?.ToString() ?? "(unknown project)";
                var clientId   = reader["ClientID"]?.ToString() ?? "";
                var clientName = reader["ClientName"] is DBNull ? null : reader["ClientName"]?.ToString();
                var pmName     = reader["PmName"] is DBNull ? null : reader["PmName"]?.ToString();
                var currency   = reader["Currency"]?.ToString() ?? "";
                var origAmt    = reader["OriginalAmount"] is DBNull ? (decimal?)null : Convert.ToDecimal(reader["OriginalAmount"]);
                var outstand   = reader["OutstandingBalance"] is DBNull ? 0m : Convert.ToDecimal(reader["OutstandingBalance"]);
                var invDate    = reader["InvoiceDate"] is DateTime dt ? dt : (DateTime?)null;
                var daysOut    = reader["DaysOutstanding"] is DBNull ? 0 : Convert.ToInt32(reader["DaysOutstanding"]);
                var clOpenN    = reader["ClientOpenInvoiceCount"] is DBNull ? 0 : Convert.ToInt32(reader["ClientOpenInvoiceCount"]);
                var clTotal    = reader["ClientTotalOutstanding"] is DBNull ? 0m : Convert.ToDecimal(reader["ClientTotalOutstanding"]);
                var clOver90   = reader["ClientOver90Outstanding"] is DBNull ? 0m : Convert.ToDecimal(reader["ClientOver90Outstanding"]);

                alerts.Add(Build(invoice, wbs1, projName, clientId, clientName, pmName, currency, origAmt, outstand, invDate, daysOut, clOpenN, clTotal, clOver90));
            }
        }
        catch (Exception ex)
        {
            // Row 10464: no alerts would read as no overdue AR, and AlertRunner only logs an exception, so a failed read is
            // itself an alert. The subject carries the date: an alert repeated within 7 days is dropped as a duplicate.
            _logger.LogError(ex, "ArAgingRule could not read AR ageing; the run says so in an alert.");
            alerts.Add(CouldNotRead(ex, DateTime.Today, alerts.Count));
        }

        return alerts;
    }

    /// <summary>The alert for a failed read. A read that broke off after some invoices were listed keeps those alerts, so then
    /// it says the list may be incomplete, not that the run says nothing.</summary>
    public RichAlert CouldNotRead(Exception ex, DateTime today, int alreadyListed) => new(
        RuleId: RuleId,
        Section: Section,
        Severity: AlertSeverity.High,
        Title: alreadyListed == 0 ? "AR ageing could not be read" : "AR ageing could not be read in full",
        Body: $"The check for invoices over 90 days old could not read Deltek on {today:yyyy-MM-dd} ({ex.GetType().Name}). " +
              (alreadyListed == 0 ? "This run therefore says nothing about invoices over 90 days old: it does not mean there are none. "
                  : $"The read broke off after {alreadyListed} invoice(s) over 90 days old, listed in this run; the list may be incomplete. ") +
              "The MCP server log has the full error.",
        Subject: $"read-failed-{today:yyyy-MM-dd}");

    /// <summary>The alert for one invoice. The client totals are the client's invoices in THIS invoice's currency.
    /// <paramref name="origAmt"/> is null and <paramref name="currency"/> blank when the ledger holds no invoice entry; the
    /// alert says so (it read "original face value 0").</summary>
    public RichAlert Build(string invoice, string wbs1, string projName, string clientId, string? clientName, string? pmName,
        string currency, decimal? origAmt, decimal outstand, DateTime? invDate, int daysOut, int clOpenN, decimal clTotal, decimal clOver90)
    {
        var known = !string.IsNullOrWhiteSpace(currency);
        string Amount(decimal v) => known ? $"{currency.Trim()} {v:N0}" : $"{v:N0}";
        var currencyNote = known ? "" : " (currency not in the ledger)";
        // Friendly client identity. Prefer ClientInfo.Name. Fall back to the
        // raw ClientID only if the name is missing AND the ID isn't a GUID
        // (GUIDs are useless to humans). Last resort: project name only.
        var clientLabel = !string.IsNullOrWhiteSpace(clientName)
            ? clientName
            : (clientId.Length == 32 || clientId.Contains('-')
                ? "(client name not in Deltek)"
                : clientId);
        var pmLabel = string.IsNullOrWhiteSpace(pmName) ? "PM unset" : $"PM {pmName}";

        // Severity: high if >= $100K + > 120d, or any single >$200K, or >2 years old.
        //           medium otherwise.
        var severity = (outstand >= 100_000m && daysOut > 120) || outstand >= 200_000m || daysOut > 730
            ? AlertSeverity.High
            : AlertSeverity.Medium;

        var title = $"AR risk: {clientLabel} - {Amount(outstand)}{currencyNote} outstanding {daysOut}d on {wbs1}";

        // Body assembly. Dense paragraph with all the numbers a COO would
        // want to make a call without opening Deltek.
        var ageNote = daysOut > 730 ? "Over 2 years old - likely a write-off candidate worth verifying with the client. "
                    : daysOut > 365 ? "Over 1 year outstanding - escalate beyond standard collections cadence. "
                                    : "Past the standard 90-day cadence - direct outreach to the client's AP contact recommended. ";

        // Client-AR posture sentence. Tells you whether this is a one-off or
        // a pattern. The math is on the SQL side; we just narrate.
        // The counts are per currency, so with no ledger currency they hold only other invoices like this one.
        string posture;
        if (!known)
        {
            posture = clOpenN <= 1
                ? $"No other open invoice for {clientLabel} is missing its currency; any open invoices in a known currency are not counted here. "
                : $"{clientLabel} has {clOpenN} open invoices with no currency in the ledger, totalling {Amount(clTotal)}, " +
                  $"of which {Amount(clOver90)} is >90 days; any open invoices in a known currency are not counted here. ";
        }
        else if (clOpenN <= 1)
        {
            posture = $"This is the only currently-open {currency.Trim()} invoice for {clientLabel}. ";
        }
        else
        {
            var pctOver90 = clTotal > 0 ? (clOver90 / clTotal) : 0m;
            posture = $"{clientLabel} has {clOpenN} open {currency.Trim()} invoices totalling {Amount(clTotal)}, " +
                      $"of which {Amount(clOver90)} ({pctOver90:P0}) is also >90 days. " +
                      (pctOver90 >= 0.6m ? "Pattern across the whole relationship, not a one-off. "
                                         : "Mostly current — this old invoice looks like an outlier in their account. ");
        }

        var body =
            $"Invoice {invoice} on project {wbs1} ({projName}), {pmLabel}, for {clientLabel} is {daysOut} days outstanding " +
            $"as of {DateTime.Today:yyyy-MM-dd}. " +
            $"Outstanding balance: {Amount(outstand)}{currencyNote} ({(origAmt is decimal o ? "original face value " + Amount(o) : "original face value not in the ledger")}). " +
            $"Invoice date: {invDate:yyyy-MM-dd}. " +
            posture +
            ageNote;

        return new RichAlert(
            RuleId: RuleId,
            Section: Section,
            Severity: severity,
            Title: title,
            Body: body,
            Subject: invoice);
    }
}
