#nullable enable
using System;
using System.Collections.Generic;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kor.Operations;

internal static class FinancialsModule
{
    internal static IServiceCollection AddFinancialsServices(this IServiceCollection services)
    {
        var deltekOdbcOptions = CompositionHelpers.GetDeltekOdbcOptions();
        var financialsOptions = CompositionHelpers.GetFinancialsOptions();

        services.AddSingleton(deltekOdbcOptions);
        services.AddSingleton(financialsOptions);
        services.AddSingleton<VpOdbcDsnFactory>(_ => DeltekFactory(deltekOdbcOptions));
        services.AddTransient<GlProfitLossService>();
        services.AddTransient<BilledFinancialsService>();
        services.AddTransient(sp => new FinancialsService(
            sp.GetRequiredService<DeltekOdbcOptions>(),
            sp.GetRequiredService<FinancialsOptions>(),
            // Same delegate used by ExecutiveSummaryService — provider is
            // registered below, both consumers reuse the closure.
            sp.GetService<ActiveCollectionsInvoiceProvider>(),
            sp.GetRequiredService<VpOdbcDsnFactory>()));   // D02: the registered factory, not a second one
        services.AddTransient(sp => new ExecutiveSummaryDeltekLoader(sp.GetRequiredService<DeltekOdbcOptions>(), sp.GetRequiredService<FinancialsOptions>()));
        // Phase 12-5a: bridge ExecutiveSummaryService → CollectionsClient via
        // a delegate so the public service stays decoupled from the internal
        // client type. When MCP isn't configured, GetActiveCaseInvoicesAsync
        // returns an empty list and the tile degrades silently.
        services.AddTransient<ActiveCollectionsInvoiceProvider>(sp => async ct =>
        {
            var client = sp.GetService<CollectionsClient>();
            if (client is null || !client.IsConfigured)
            {
                return null;
            }

            var rows = await client.GetActiveCaseInvoicesAsync(ct).ConfigureAwait(false);
            return new HashSet<(string Wbs1, string Invoice)>(
                rows.Select(r => ((r.wbS1 ?? string.Empty).Trim(), (r.invoiceNumber ?? string.Empty).Trim())));
        });
        services.AddTransient<ExecutiveSummaryService>();
        services.AddTransient<ExecutiveSummaryViewModel>();
        services.AddTransient<PartnerFinancialsViewModel>();
        services.AddTransient<FinancialsViewModel>();

        return services;
    }

    /// <summary>D02 (row 2451): the one way the Deltek ODBC factory is built from the options (DSN defaults
    /// to "Deltek"). The registration above and FinancialsService's fallback both call it.</summary>
    internal static VpOdbcDsnFactory DeltekFactory(DeltekOdbcOptions options)
    {
        var dsn = string.IsNullOrWhiteSpace(options.Dsn) ? "Deltek" : options.Dsn;
        return new VpOdbcDsnFactory(dsn, options.User ?? "", options.Password ?? "", () => new Dictionary<string, string>());
    }
}
