#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kor.Operations.App.Tests;

// D97 / D100 (Codex 20 Dec, round 2): a test that cannot run here reports SKIPPED, not passed. xunit 2.9.2 has no runtime
// skip (searched its execution DLLs for a dynamic-skip token: none), and no package is added for one.
// COVERS: how a skip is reported (the run's Skipped count). DOES NOT COVER: whether the test, when it runs, checks the right
// thing. A same-class fault it would NOT catch: a test that still returns early on its own instead of using these.

/// <summary>
/// A live Deltek read: skipped unless KOR_FINANCIALS_RENDER_LIVE=1 (the LiveHubFactAttribute pattern in
/// OpportunityHubLiveTests). <see cref="AlsoNeeds"/> names a second variable the test needs (e.g. KOR_GRADE_PERSON).
/// </summary>
public sealed class LiveFinancialsFactAttribute : FactAttribute
{
    public const string Variable = "KOR_FINANCIALS_RENDER_LIVE";

    public LiveFinancialsFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
            Skip = $"Opt-in live Deltek read: set {Variable}=1 in the process environment.";
    }

    private string? _alsoNeeds;

    /// <summary>A second environment variable that must be set too; skipped (naming it) when it is not.</summary>
    public string? AlsoNeeds
    {
        get => _alsoNeeds;
        set
        {
            _alsoNeeds = value;
            if (Skip is null && !string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(value)))
                Skip = $"Needs {value} set in the process environment.";
        }
    }
}

/// <summary>
/// A fact that may stand down at RUN time, from what its own fixture found (e.g. LocalDB not there): the test calls
/// <see cref="StandDown.Unless"/>, and the run reports it skipped with the reason instead of passed.
/// </summary>
[XunitTestCaseDiscoverer("Kor.Operations.App.Tests.StandDownFactDiscoverer", "Kor.Operations.App.Tests")]
public sealed class StandDownFactAttribute : FactAttribute
{
}

/// <summary>Thrown by <see cref="StandDown.Unless"/>; a [StandDownFact] reports it as a skip.</summary>
public sealed class StandDownException : Exception
{
    public StandDownException(string reason) : base(reason) { }
}

public static class StandDown
{
    /// <summary>Stands the test down (reported skipped, with <paramref name="reason"/>) unless <paramref name="canRun"/>.</summary>
    public static void Unless(bool canRun, string reason)
    {
        if (!canRun) throw new StandDownException(reason);
    }
}

public sealed class StandDownFactDiscoverer : IXunitTestCaseDiscoverer
{
    private readonly IMessageSink _diagnosticMessageSink;

    public StandDownFactDiscoverer(IMessageSink diagnosticMessageSink) => _diagnosticMessageSink = diagnosticMessageSink;

    public IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo factAttribute)
    {
        yield return new StandDownTestCase(_diagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(),
            discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod);
    }
}

public sealed class StandDownTestCase : XunitTestCase
{
    [Obsolete("Called by the de-serializer; should only be called by deriving classes for de-serialization purposes")]
    public StandDownTestCase() { }

    public StandDownTestCase(IMessageSink diagnosticMessageSink, TestMethodDisplay defaultMethodDisplay,
        TestMethodDisplayOptions defaultMethodDisplayOptions, ITestMethod testMethod)
        : base(diagnosticMessageSink, defaultMethodDisplay, defaultMethodDisplayOptions, testMethod) { }

    public override async Task<RunSummary> RunAsync(IMessageSink diagnosticMessageSink, IMessageBus messageBus,
        object[] constructorArguments, ExceptionAggregator aggregator, CancellationTokenSource cancellationTokenSource)
    {
        var bus = new StandDownMessageBus(messageBus);
        var summary = await base.RunAsync(diagnosticMessageSink, bus, constructorArguments, aggregator, cancellationTokenSource)
            .ConfigureAwait(false);
        summary.Failed -= bus.StoodDown;
        summary.Skipped += bus.StoodDown;
        return summary;
    }
}

/// <summary>Turns a test failed by a <see cref="StandDownException"/> into a skipped one; passes everything else on.</summary>
internal sealed class StandDownMessageBus : IMessageBus
{
    private readonly IMessageBus _inner;

    public StandDownMessageBus(IMessageBus inner) => _inner = inner;

    public int StoodDown { get; private set; }

    public bool QueueMessage(IMessageSinkMessage message)
    {
        if (message is ITestFailed failed && failed.ExceptionTypes.Length > 0
            && failed.ExceptionTypes[0] == typeof(StandDownException).FullName)
        {
            StoodDown++;
            return _inner.QueueMessage(new TestSkipped(failed.Test, failed.Messages[0]));
        }
        return _inner.QueueMessage(message);
    }

    public void Dispose() { }
}
