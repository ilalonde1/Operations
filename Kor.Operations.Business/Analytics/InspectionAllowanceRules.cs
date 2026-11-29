#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Kor.Operations.PMTools;

/// <summary>What a job's fee says about inspections: a number of visits, unlimited, or nothing entered.</summary>
public enum AllowanceKind { NotSet, Number, Unlimited }

/// <summary>
/// An inspection allowance from Deltek's "Inspections included in fee", after <see cref="InspectionAllowanceRules.Classify"/>.
/// <see cref="Included"/> is the number of visits when <see cref="Kind"/> is Number, else 0.
/// <see cref="HasVisitLimit"/> is Deltek's "Has inspection visit limit" ('Y'); it is carried but no rule reads it yet.
/// </summary>
public readonly record struct InspectionAllowance(AllowanceKind Kind, decimal Included, bool HasVisitLimit);

/// <summary>
/// The ONE allowance rule (row 2454): Unlimited / a number / Not set, Left and over-allowance, and how each is shown.
/// It lived in the app's InspectionCountRules (the Inspections page) until 27 Nov; it moved here so the Financials
/// project detail page, whose loader is per WBS1, reads the same rule. The two callers key it differently on
/// purpose: the Inspections page passes every project-level value of one five-digit job, Financials passes the one
/// value of one WBS1 (see <see cref="InspectionDaysSql"/> for why each grid keys the way it does).
/// </summary>
public static class InspectionAllowanceRules
{
    /// <summary>The figure Deltek's "Inspections included in fee" holds for a job with no limit on visits.</summary>
    public const decimal UnlimitedInspections = 99999m;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// The allowance from the "Inspections included in fee" values of one key (one WBS1, or every WBS1 of a job).
    /// Any value at or above 99999 makes it Unlimited; otherwise Included is the SUM of the positive values; a key
    /// whose values are all 0 or empty (or that has none) is Not set.
    /// </summary>
    public static InspectionAllowance Classify(IEnumerable<decimal?> includedInFee, bool hasVisitLimit = false)
    {
        var values = includedInFee.ToList();
        if (values.Any(v => v >= UnlimitedInspections)) return new InspectionAllowance(AllowanceKind.Unlimited, 0m, hasVisitLimit);
        var sum = values.Where(v => v > 0).Sum(v => v!.Value);
        return sum > 0
            ? new InspectionAllowance(AllowanceKind.Number, sum, hasVisitLimit)
            : new InspectionAllowance(AllowanceKind.NotSet, 0m, hasVisitLimit);
    }

    /// <summary>Deltek's 'Y' for "Has inspection visit limit".</summary>
    public static bool IsVisitLimit(string? flag) => string.Equals((flag ?? string.Empty).Trim(), "Y", StringComparison.OrdinalIgnoreCase);

    /// <summary>Included minus used, only when the allowance is a number; null (shown blank) when Unlimited or Not set.</summary>
    public static decimal? Left(InspectionAllowance allowance, int used)
        => allowance.Kind == AllowanceKind.Number ? allowance.Included - used : null;

    /// <summary>Over its allowance when it has a number and more inspections have been used than it allows.</summary>
    public static bool IsOverAllowance(InspectionAllowance allowance, int used)
        => allowance.Kind == AllowanceKind.Number && used > allowance.Included;

    /// <summary>"Unlimited", "Not set", the number, or "n/a" when the allowance could not be read.</summary>
    public static string IncludedText(InspectionAllowance? allowance) => allowance switch
    {
        null => "n/a",
        { Kind: AllowanceKind.Unlimited } => "Unlimited",
        { Kind: AllowanceKind.NotSet } => "Not set",
        { } a => a.Included.ToString("#,0.##", Inv),
    };

    /// <summary>Left as shown: the number (negative when over), blank when there is none.</summary>
    public static string LeftText(decimal? left) => left is { } l ? l.ToString("#,0.##;-#,0.##;0", Inv) : string.Empty;
}
