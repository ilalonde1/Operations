#nullable enable
using System;
using System.Collections.Generic;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Figures on a screen of the 14 groups of row 10574 that have no dictionary entry and rest on a stated reason, not on a
/// comparison with Deltek (the walk of 22 Dec 2026, docs/KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md).
/// <see cref="ProofRegistry.Reasons"/> files reasons by dictionary key, and these have none, so they are filed here by the
/// screen file and the binding that shows them. NOT ACCEPTED: each is for Ian to accept or refuse, apart from the 27 he
/// accepted. The offline test holds each to a binding that is still on its screen and to a reason in words.
/// </summary>
internal static class ScreenFigureReasons
{
    private const string RateIsKors = "Deltek does not hold the rate: it is the accountants' final rate or the average of the Bank of Canada's daily rates, kept in KOR's own tables. "
        + "The proof's own side reads those tables itself, so every converted figure on the screens is held to the rate.";

    /// <summary>"folder/file.xaml:binding" to the reason, in plain words.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Financials/FinancialsWindow.xaml:FxRateNote"] = "It says in words which US dollar rate the Overview uses. " + RateIsKors,
        ["Financials/ProjectFinancialDetailWindow.xaml:CurrencyNote"] = "It says in words the US dollar rate a US job's amounts were converted at. " + RateIsKors,
        ["Financials/FinancialsWindow.xaml:ForecastHistoryNote"] = "It is a notice about the read, shown only when the accounting calendar could not be read, when a billing period is on no month, or when no month has a client invoice. "
            + "What it warns of is compared: the months of the chart and their amounts are held to Deltek (5 Forecast, chart, months billed), so a month left out or misplaced shows there.",
    };
}
