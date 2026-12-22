using System.Reflection;
using Mono.Cecil;
using Shouldly;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Tests;

/// <summary>
/// The rules in docs/ARCHITECTURE-PROPOSAL.md that can be checked in Core. (Rules 3 and 4 are about the extension, which
/// the tests can't load: it references vatSys.)
/// </summary>
/// <remarks>
/// A rule that Core breaks today lists where. The lists only shrink: once something is fixed it must come off its list,
/// and anything new that breaks a rule fails the test.
/// </remarks>
public sealed class ArchitectureTests
{
    const string Core = "VSCSExtension.Core";

    static readonly Assembly CoreAssembly = typeof(IMessageBus).Assembly;

    // Every module may use these
    static readonly string[] Shared = [Core, $"{Core}.Messaging"];

    // The adapter between the UI and the modules: rule 6 lets it depend on every module
    static readonly string[] Adapters = [$"{Core}.Remote"];

    // Rule 2's violations today, as "type -> the module it reaches into"
    static readonly string[] ModulesReachingIntoOtherModules =
    [
        // Step 2: the effects follow AudioActivityChanged instead
        "VSCSExtension.Core.Audio.AudioEffects -> VSCSExtension.Core.Alerts",
        "VSCSExtension.Core.Audio.AudioEffects -> VSCSExtension.Core.Coordination",
        "VSCSExtension.Core.Audio.AudioEffects -> VSCSExtension.Core.Playback",
        "VSCSExtension.Core.Audio.AudioEffects -> VSCSExtension.Core.Radio",
        // Step 4: the capture pipeline
        "VSCSExtension.Core.Playback.Audio.OwnTxRecorder -> VSCSExtension.Core.Radio",
        "VSCSExtension.Core.Playback.Audio.OwnTxRecorder -> VSCSExtension.Core.Session",
        // Step 6: Playback becomes a module
        "VSCSExtension.Core.Playback.PlaybackService -> VSCSExtension.Core.Coordination",
        "VSCSExtension.Core.Playback.PlaybackService -> VSCSExtension.Core.Radio",
        "VSCSExtension.Core.Playback.PlaybackService -> VSCSExtension.Core.Session",
        // Step 7: providers publish state
        "VSCSExtension.Core.Alerts.AlertService -> VSCSExtension.Core.Radio",
    ];

    // Rule 5's violations today
    static readonly string[] MutableMessages =
    [
    ];

    [Fact]
    public void Rule1_CoreReferencesNeitherVatSys_NorCefSharp_NorWinForms()
    {
        var references = CoreAssembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();

        references.ShouldNotContain(r => r.StartsWith("vatSys", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain(r => r.StartsWith("CefSharp", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain("System.Windows.Forms");
    }

    [Fact]
    public void Rule2_AModuleDependsOnlyOnItself_TheBus_AndOtherModulesMessages()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(CoreAssembly.Location);

        var violations = assembly.MainModule.Types
            .Where(t => ModuleOf(t.Namespace) is { } module && !Adapters.Contains(module))
            .SelectMany(t => Dependencies(t).Select(d => (Type: t, Dependency: d)))
            .Where(x => !IsAllowed(ModuleOf(x.Type.Namespace)!, x.Dependency))
            .Select(x => $"{x.Type.FullName} -> {ModuleOf(x.Dependency)}")
            .Distinct()
            .Order()
            .ToArray();

        violations.ShouldBe(ModulesReachingIntoOtherModules.Order().ToArray(),
            "A module may use itself, Messaging, and other modules' Messages only. Take what's been fixed off the list; " +
            "don't add to it.");
    }

    [Fact]
    public void Rule5_MessagesAreSealedImmutableRecords()
    {
        var violations = CoreAssembly.GetTypes()
            .Where(t => t.Namespace?.EndsWith(".Messages", StringComparison.Ordinal) == true)
            .Where(t => !t.Name.StartsWith('<'))
            .Where(t => !IsSealedImmutableRecord(t))
            .Select(t => t.FullName!)
            .Order();

        violations.ShouldBe(MutableMessages.Order());
    }

    /// <summary>The module a namespace is in: Core's namespaces one level down. Null outside them.</summary>
    static string? ModuleOf(string ns)
    {
        if (!ns.StartsWith($"{Core}.", StringComparison.Ordinal)) return null;
        var module = string.Join(".", ns.Split('.').Take(3));
        return Shared.Contains(module) ? null : module;
    }

    /// <summary>Whether a type in <paramref name="module"/> may use a type in the namespace <paramref name="dependency"/>.</summary>
    static bool IsAllowed(string module, string dependency) =>
        ModuleOf(dependency) is not { } other // Outside Core, or shared
        || other == module
        || dependency == $"{other}.Messages"
        || dependency.StartsWith($"{other}.Messages.", StringComparison.Ordinal);

    /// <summary>The namespaces of every type <paramref name="type"/> (and the types nested in it) uses.</summary>
    static IEnumerable<string> Dependencies(TypeDefinition type)
    {
        var found = new HashSet<string>();

        void Add(TypeReference? reference)
        {
            switch (reference)
            {
                case null or GenericParameter:
                    return;
                case GenericInstanceType generic:
                    Add(generic.ElementType);
                    foreach (var argument in generic.GenericArguments) Add(argument);
                    return;
                case TypeSpecification specification: // Arrays, pointers, by-refs, modifiers
                    Add(specification.ElementType);
                    return;
            }

            var outermost = reference;
            while (outermost.DeclaringType is not null) outermost = outermost.DeclaringType;
            found.Add(outermost.Namespace);
        }

        void AddAttributes(Mono.Cecil.ICustomAttributeProvider provider)
        {
            foreach (var attribute in provider.CustomAttributes) Add(attribute.AttributeType);
        }

        void AddMember(MemberReference member)
        {
            switch (member)
            {
                case TypeReference t:
                    Add(t);
                    break;
                case FieldReference f:
                    Add(f.DeclaringType);
                    Add(f.FieldType);
                    break;
                case MethodReference m:
                    Add(m.DeclaringType);
                    Add(m.ReturnType);
                    foreach (var p in m.Parameters) Add(p.ParameterType);
                    if (m is GenericInstanceMethod g) foreach (var a in g.GenericArguments) Add(a);
                    break;
            }
        }

        void Walk(TypeDefinition t)
        {
            AddAttributes(t);
            Add(t.BaseType);
            foreach (var i in t.Interfaces) Add(i.InterfaceType);
            foreach (var g in t.GenericParameters) foreach (var c in g.Constraints) Add(c.ConstraintType);
            foreach (var f in t.Fields)
            {
                AddAttributes(f);
                Add(f.FieldType);
            }

            foreach (var p in t.Properties)
            {
                AddAttributes(p);
                Add(p.PropertyType);
            }

            foreach (var e in t.Events) Add(e.EventType);
            foreach (var m in t.Methods)
            {
                AddAttributes(m);
                Add(m.ReturnType);
                foreach (var p in m.Parameters) Add(p.ParameterType);
                foreach (var g in m.GenericParameters) foreach (var c in g.Constraints) Add(c.ConstraintType);
                if (!m.HasBody) continue;
                foreach (var v in m.Body.Variables) Add(v.VariableType);
                foreach (var instruction in m.Body.Instructions)
                {
                    if (instruction.Operand is MemberReference member) AddMember(member);
                }
            }

            foreach (var nested in t.NestedTypes) Walk(nested);
        }

        Walk(type);
        return found;
    }

    static bool IsSealedImmutableRecord(Type type)
    {
        // A record has a compiler-made EqualityContract
        var isRecord = type.GetProperty("EqualityContract", BindingFlags.NonPublic | BindingFlags.Instance) is not null;
        if (!type.IsSealed || !isRecord) return false;

        // Every property is read-only or init-only, and every field is read-only
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return properties.All(p => p.SetMethod is null || IsInitOnly(p.SetMethod)) && fields.All(f => f.IsInitOnly);
    }

    static bool IsInitOnly(MethodInfo setter) => setter.ReturnParameter.GetRequiredCustomModifiers()
        .Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");
}
