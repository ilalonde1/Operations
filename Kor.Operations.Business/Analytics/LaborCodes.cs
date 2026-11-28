namespace Kor.Operations.Financials;

/// <summary>
/// Deltek Vantagepoint tkDetail.LaborCode values - the one copy. Used by the app's Financials and PM Tools
/// and by the analytics services here (it was internal in Kor.Operations.App, so ProjectAnalyticsService,
/// EmployeeAnalyticsService, FirmAnalyticsService and InspectionDaysSql kept their own copies, and
/// UtilizationService and FirmHealthService wrote 70/80 into their SQL, until 27 Nov - Codex audit row 2451).
/// The metric definition texts (Definitions.*.cs Formula strings) still spell the numbers for people to read.
/// </summary>
public static class LaborCodes
{
    public const int Engineering = 10;
    public const int Drafting    = 20;
    public const int Checking    = 30;
    public const int Inspection  = 40;
    public const int DocPrep     = 50;
    public const int General     = 60;
    public const int Admin       = 70;
    public const int NonBillable = 80;
}
