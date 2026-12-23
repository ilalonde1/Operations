#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Kor.Operations.TestSupport;
using Xunit;

namespace Kor.Operations.App.Tests;

/// <summary>
/// Loading this test assembly must not read configuration and must not start WPF (22 Dec 2026). A live run points the process at
/// the built app's config before anything reads it (InspectionsWindowRenderTests.BuiltAppServices) and refuses otherwise. That day
/// the test-window guard's module initializer read FrameworkElement.SizeChangedEvent; FrameworkElement's static constructor made a
/// Dispatcher, the Dispatcher's first window message ran BaseCompatibilityPreferences' static constructor, and that reads
/// ConfigurationManager.AppSettings - on xunit's discovery thread, before any test. Every live Financials test then refused.
///
/// Covers, in the process the tests run in:
///  - what the module initializer itself brought in: TestWindows reads the loaded assemblies before and after its load-time work,
///    and no System.Configuration assembly and no WPF theme may be among the new ones. Any read of the app's configuration
///    loads System.Configuration.ConfigurationManager, and so does WPF's first Dispatcher (the chain above), so its absence
///    says both "configuration was not read" and "WPF was not started". PresentationFramework and DirectWriteForwarder are
///    allowed: setting WindowFit.OffInTests loads the Window type (a type load; measured to read nothing);
///  - that the assembly has one module initializer, TestWindows.Start, so there is no second place to do it;
///  - by reading the compiled code: outside the nested class Wpf (and StateOf), no method of TestWindows - the initializer, what
///    it calls, the AssemblyLoad handler, the guard - names a member or a type of a WPF or System.Configuration assembly; and
///    the reader does see such names where they are (Wpf.Register), so an empty answer is not a blind reader;
///  - that the guard is attached to WPF only once a WPF theme assembly is loaded: in a run that opens no window it stays detached.
/// Does not cover: a static constructor or a fixture of a test class that reads configuration (that is the test's own doing, at
/// its own time, not at load); a module initializer in ANOTHER assembly the tests load; a process in which the configuration
/// assembly was already loaded before this assembly's code first ran (the first check compares before and after, and would see
/// nothing new - measured 22 Dec under dotnet test: it is not loaded then); a WPF or configuration use reached
/// through a helper outside TestWindows that the initializer is later made to call (the first check still sees its effect, the
/// code reading does not see it); the live order itself, which only a live run shows (DeltekProofLiveTests with
/// KOR_FINANCIALS_RENDER_LIVE=1). The same file is linked into Kor.Operations.EngineeringTools.Tests, where TestWindowGuardTests
/// makes the first check for that assembly; the other three run here only.
/// A same-class fault it would NOT catch: a test that makes a WPF element before its live run points the configuration - WPF
/// reads configuration itself with the first Dispatcher, with or without this guard.
/// </summary>
public sealed class TestAssemblyLoadTests
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    [Fact]
    public void Loading_the_test_assembly_reads_no_configuration_and_starts_no_WPF()
    {
        var unwanted = TestWindows.LoadedByStart.Where(TestWindows.StartedWpfOrConfiguration).ToList();
        Assert.True(unwanted.Count == 0,
            $"The module initializer of {typeof(TestAssemblyLoadTests).Assembly.GetName().Name} loaded {string.Join(", ", unwanted)} (everything it loaded: {string.Join(", ", TestWindows.LoadedByStart)}). " +
            "Nothing that runs at assembly load may start WPF or read configuration: a live run must point the configuration first.");
    }

    [Fact]
    public void The_assembly_has_one_module_initializer_and_it_is_the_window_guards()
    {
        var initializers = typeof(TestAssemblyLoadTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(Any))
            .Where(method => method.IsDefined(typeof(ModuleInitializerAttribute), inherit: false))
            .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}")
            .ToList();
        Assert.Equal(new[] { "Kor.Operations.TestSupport.TestWindows.Start" }, initializers);
    }

    [Fact]
    public void Outside_its_Wpf_class_the_window_guard_names_nothing_of_WPF_or_configuration()
    {
        var wpf = typeof(TestWindows).GetNestedType("Wpf", BindingFlags.NonPublic);
        Assert.NotNull(wpf);

        var named = new List<string>();
        foreach (var type in WithNested(typeof(TestWindows), skip: wpf!))
        {
            foreach (var field in type.GetFields(Any))
                named.AddRange(AssembliesOf(field.FieldType).Where(TestWindows.IsWpfOrConfiguration).Select(a => $"{type.Name}.{field.Name} (field type): {a}"));
            foreach (var method in type.GetMethods(Any).Cast<MethodBase>().Concat(type.GetConstructors(Any)))
            {
                if (type == typeof(TestWindows) && method.Name == nameof(TestWindows.StateOf)) continue;
                named.AddRange(Named(method).Where(TestWindows.IsWpfOrConfiguration).Select(a => $"{type.Name}.{method.Name}: {a}"));
            }
        }

        Assert.True(named.Count == 0, $"TestWindows names WPF or configuration outside its Wpf class:{Environment.NewLine}{string.Join(Environment.NewLine, named.Distinct())}");

        // The reader is not blind: where WPF is used, it finds it.
        var register = wpf!.GetMethod("Register", Any);
        Assert.NotNull(register);
        Assert.Contains("PresentationFramework", Named(register!));
    }

    [Fact]
    public void The_window_guard_is_attached_only_once_a_WPF_theme_is_loaded()
        => Assert.True(!TestWindows.Attached || TestWindows.LoadedNow().Any(TestWindows.IsWpfTheme),
            "The test-window guard is registered with WPF although no WPF theme assembly is loaded: it attached too early, and attaching starts WPF, which reads configuration.");

    private static IEnumerable<Type> WithNested(Type type, Type skip)
    {
        if (type == skip) yield break;
        yield return type;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            foreach (var inner in WithNested(nested, skip))
                yield return inner;
    }

    /// <summary>The simple names of the assemblies whose types or members the method names: its signature, its locals, and every
    /// field, method and type token in its body.</summary>
    private static HashSet<string> Named(MethodBase method)
    {
        var assemblies = new HashSet<string>(StringComparer.Ordinal);
        void Add(Type? type)
        {
            foreach (var name in AssembliesOf(type)) assemblies.Add(name);
        }

        foreach (var parameter in method.GetParameters()) Add(parameter.ParameterType);
        if (method is MethodInfo info) Add(info.ReturnType);
        var body = method.GetMethodBody();
        if (body is null) return assemblies;
        foreach (var local in body.LocalVariables) Add(local.LocalType);

        var il = body.GetILAsByteArray()!;
        var typeArguments = method.DeclaringType is { IsGenericType: true } declaring ? declaring.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var at = 0;
        while (at < il.Length)
        {
            short value = il[at++];
            if (value == 0xFE) value = unchecked((short)(0xFE00 | il[at++]));
            var code = OpCodesByValue[value];
            switch (code.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    at += 1;
                    break;
                case OperandType.InlineVar:
                    at += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    at += 8;
                    break;
                case OperandType.InlineSwitch:
                    at += 4 + 4 * BitConverter.ToInt32(il, at);
                    break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                    var member = method.Module.ResolveMember(BitConverter.ToInt32(il, at), typeArguments, methodArguments);
                    at += 4;
                    Add(member as Type ?? member?.DeclaringType);
                    if (member is FieldInfo field) Add(field.FieldType);
                    if (member is MethodBase called)
                    {
                        foreach (var parameter in called.GetParameters()) Add(parameter.ParameterType);
                        if (called is MethodInfo calledInfo) Add(calledInfo.ReturnType);
                        if (called.IsGenericMethod)
                            foreach (var argument in called.GetGenericArguments()) Add(argument);
                    }

                    break;
                default: // InlineBrTarget, InlineI, InlineSig, InlineString, ShortInlineR: four bytes
                    at += 4;
                    break;
            }
        }

        return assemblies;
    }

    private static IEnumerable<string> AssembliesOf(Type? type)
    {
        if (type is null) yield break;
        if (type.HasElementType)
        {
            foreach (var name in AssembliesOf(type.GetElementType())) yield return name;
            yield break;
        }

        if (type.IsGenericParameter) yield break;
        yield return type.Assembly.GetName().Name ?? "";
        if (!type.IsGenericType) yield break;
        foreach (var argument in type.GetGenericArguments())
            foreach (var name in AssembliesOf(argument))
                yield return name;
    }
}
