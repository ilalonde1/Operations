// A fixed FxRates for tests. It lived in Kor.Operations.Business (FxRateStore.cs) with no production caller, which
// OrphanedPublicTypeTests rightly refuses; a type only tests use belongs with the tests.
using System;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Financials;

namespace Kor.Operations.Tests.Financials;

internal sealed class FixedFxRatesSource : IFxRatesSource
{
    private readonly FxRates _rates;

    public FixedFxRatesSource(FxRates rates) => _rates = rates ?? throw new ArgumentNullException(nameof(rates));

    public Task<FxRates> LoadAsync(CancellationToken ct) => Task.FromResult(_rates);

    public FxRates Load() => _rates;
}
