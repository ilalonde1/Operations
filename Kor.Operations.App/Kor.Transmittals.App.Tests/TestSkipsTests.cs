#nullable enable
using System;
using System.Collections.Generic;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kor.Operations.App.Tests;

/// <summary>
/// D100 (Codex 20 Dec, round 2): StandDownMessageBus reports a test failed by a StandDownException as SKIPPED, with its
/// reason, and leaves every other failure a failure. COVERS: the message the runner is given. DOES NOT COVER: the run
/// summary arithmetic in StandDownTestCase.RunAsync, or LiveFinancialsFactAttribute (both seen in a real run: the ledger
/// gives the Skipped counts). A same-class fault it would NOT catch: a [Fact] (not [StandDownFact]) calling StandDown.Unless,
/// which fails instead of skipping.
/// </summary>
public sealed class TestSkipsTests
{
    private sealed class Collect : IMessageBus
    {
        public List<IMessageSinkMessage> Got { get; } = new();
        public bool QueueMessage(IMessageSinkMessage message) { Got.Add(message); return true; }
        public void Dispose() { }
    }

    private static ITest ATest()
    {
        var assembly = new TestAssembly(Reflector.Wrap(typeof(TestSkipsTests).Assembly));
        var collection = new TestCollection(assembly, null, "skips");
        var testClass = new TestClass(collection, Reflector.Wrap(typeof(TestSkipsTests)));
        var method = new TestMethod(testClass, Reflector.Wrap(typeof(TestSkipsTests).GetMethod(nameof(AStandDownIsReportedSkipped_AnyOtherFailureStaysAFailure))!));
        var testCase = new XunitTestCase(new NullMessageSink(), TestMethodDisplay.ClassAndMethod, TestMethodDisplayOptions.None, method);
        return new XunitTest(testCase, "skips");
    }

    private static TestFailed Failed(ITest test, Type exception, string message)
        => new(test, 0m, "", new[] { exception.FullName! }, new[] { message }, new[] { "" }, new[] { -1 });

    [Fact]
    public void AStandDownIsReportedSkipped_AnyOtherFailureStaysAFailure()
    {
        var inner = new Collect();
        var bus = new StandDownMessageBus(inner);
        var test = ATest();

        bus.QueueMessage(Failed(test, typeof(StandDownException), "LocalDB did not open"));
        bus.QueueMessage(Failed(test, typeof(InvalidOperationException), "a real fault"));

        var skipped = Assert.IsAssignableFrom<ITestSkipped>(inner.Got[0]);
        Assert.Equal("LocalDB did not open", skipped.Reason);
        Assert.IsAssignableFrom<ITestFailed>(inner.Got[1]);
        Assert.Equal(1, bus.StoodDown);
    }

    [Fact]
    public void StandDownUnless_ThrowsOnlyWhenTheTestCannotRun()
    {
        StandDown.Unless(true, "unused");
        Assert.Equal("why", Assert.Throws<StandDownException>(() => StandDown.Unless(false, "why")).Message);
    }
}
