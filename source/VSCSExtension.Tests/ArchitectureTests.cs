using System.Reflection;
using Mono.Cecil;
using Shouldly;
using VSCSExtension.Core.Messaging;

namespace VSCSExtension.Tests;

/// <summary>
/// The architecture's rules, and the conventions that can be checked in code:
/// <list type="number">
/// <item>Core never references vatSys, CefSharp or WinForms.</item>
/// <item>A Core module depends only on itself, the shared parts (Core's root, Messaging, AudioProcessing), and other
/// modules' Messages.</item>
/// <item>Only VSCSExtension.VatSys uses vatSys's types; only its Attachments (and VatSysBridge) those of Audio for
/// VATSIM (AFV) and Mumble.</item>
/// <item>The taps use nothing in Core but the capture contracts.</item>
/// <item>Messages are sealed or abstract immutable records.</item>
/// <item>Only RemoteHub (and the composition root) may depend on every module.</item>
/// <item>AudioProcessing uses nothing else in Core: samples in, samples out.</item>
/// </list>
/// Rules 3 and 4 are about the extension, which the tests read from its built assembly (they can't load it, or build
/// it: it references vatSys).
/// </summary>
/// <remarks>
/// A rule that the code breaks today lists where. The lists only shrink: once something is fixed it must come off its list,
/// and anything new that breaks a rule fails the test.
/// </remarks>
public sealed class ArchitectureTests
{
    const string Core = "VSCSExtension.Core";

    static readonly Assembly CoreAssembly = typeof(IMessageBus).Assembly;

    // Every module may use these: the bus, the settings, the frequency format, and the audio processing
    const string AudioProcessing = $"{Core}.AudioProcessing";
    static readonly string[] Shared = [Core, $"{Core}.Messaging", AudioProcessing];

    // The adapter between the UI and the modules: rule 6 lets it depend on every module
    static readonly string[] Adapters = [$"{Core}.Remote"];

    // Rule 2's violations today, as "type -> the module it reaches into"
    static readonly string[] ModulesReachingIntoOtherModules =
    [
    ];

    // Rule 5's violations today
    static readonly string[] MutableMessages =
    [
    ];

    // vatSys's own assemblies, and those of Audio for VATSIM (AFV, the GeoVR client) and Mumble, which vatSys uses for
    // the radios and the lines
    static readonly string[] VatSysAssemblies = ["vatSys", "VATSYSControls"];
    static readonly string[] AfvAndMumbleAssemblies = ["GeoVR.Client", "GeoVR.Shared", "MumbleSharp"];

    // Rule 3's violations today, as "type -> the assembly it references"
    static readonly string[] VatSysOutsideItsAdapters =
    [
        // The windows are vatSys forms, and show vatSys's controls
        "VSCSExtension.Windows.RadioMessagesWindow -> vatSys",
        "VSCSExtension.Windows.RadioMessagesWindow -> VATSYSControls",
        "VSCSExtension.Windows.VscsBrowserWindow -> vatSys",
        "VSCSExtension.Windows.WindowManager -> vatSys",
        // vatSys's Files folder, for the log and the settings
        "VSCSExtension.Extension -> vatSys",
        "VSCSExtension.ExtensionSettings -> vatSys",
    ];

    // Rule 4: all a tap may use of Core
    static readonly string[] CaptureContracts =
    [
        $"{Core}.Capture.ICaptureWriter",
        $"{Core}.Capture.SourceId",
        $"{AudioProcessing}.CaptureFormat",
        $"{Core}.Capture.OwnVoiceInput",
    ];

    // Rule 4's violations today, as "tap -> the Core type it uses"
    static readonly string[] TapsUsingMoreOfCore =
    [
    ];

    // The volatile fields from before the convention (no volatile: a plain field, or a lock), as "type.field"
    static readonly string[] VolatileFields =
    [
        "VSCSExtension.Core.Audio.DiscordDucker.state",
        "VSCSExtension.VatSys.Attachments.ReceiverTap.detached",
        "VSCSExtension.VatSys.Attachments.ReceiverTap.silencing",
        "VSCSExtension.VatSys.Input.InputPoller.disposed",
        "VSCSExtension.VatSys.Input.InputPoller.paused",
        "VSCSExtension.VatSys.VatSysRequestBreak._supported",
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
            .SelectMany(t => Dependencies(t).Select(d => (Type: t, Dependency: d.Namespace)))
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
    public void Rule5_MessagesAreSealedOrAbstractImmutableRecords()
    {
        var violations = CoreAssembly.GetTypes()
            .Where(t => t.Namespace?.EndsWith(".Messages", StringComparison.Ordinal) == true)
            .Where(t => !t.Name.StartsWith('<') && !t.IsEnum) // An enum is a value a message carries
            .Where(t => !IsSealedImmutableRecord(t))
            .Select(t => t.FullName!)
            .Order();

        violations.ShouldBe(MutableMessages.Order());
    }

    [Fact]
    public void Rule7_AudioProcessingUsesNothingElseInCore()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(CoreAssembly.Location);

        var violations = assembly.MainModule.Types
            .Where(t => t.Namespace == AudioProcessing)
            .SelectMany(t => Dependencies(t).Select(d => (Type: t, Dependency: d)))
            .Where(x => IsCore(x.Dependency.Namespace) && x.Dependency.Namespace != AudioProcessing)
            .Select(x => $"{x.Type.FullName} -> {x.Dependency.FullName}")
            .Distinct()
            .Order()
            .ToArray();

        violations.ShouldBeEmpty("Audio processing takes samples and gives samples: no bus, no modules, no settings.");
    }

    [Fact]
    public void Rule3_OnlyTheVatSysAdapters_ReferenceVatSys_AndOnlyTheAttachments_AfvAndMumble()
    {
        using var assembly = ReadExtension();

        var violations = ExtensionTypes(assembly)
            .SelectMany(t => Dependencies(t).Select(d => (Type: t, Assembly: AssemblyOf(d))))
            .Where(x => x.Assembly is not null && !MayReference(x.Type, x.Assembly))
            .Select(x => $"{x.Type.FullName} -> {x.Assembly}")
            .Distinct()
            .Order()
            .ToArray();

        violations.ShouldBe(VatSysOutsideItsAdapters.Order().ToArray(),
            "Only VSCSExtension.VatSys may use vatSys's types, and only its Attachments (and VatSysBridge) AFV's and " +
            "Mumble's. Take what's been fixed off the list; don't add to it.");
    }

    [Fact]
    public void Rule4_TheTapsUseNothingInCore_ButTheCaptureContracts()
    {
        using var assembly = ReadExtension();

        var taps = ExtensionTypes(assembly)
            .Where(t => t.Name.EndsWith("Tap", StringComparison.Ordinal) || t.Name.EndsWith("Taps", StringComparison.Ordinal))
            .ToArray();
        var violations = taps
            .SelectMany(t => Dependencies(t).Select(d => (Type: t, Dependency: d)))
            .Where(x => IsCore(x.Dependency.Namespace) && !CaptureContracts.Contains(x.Dependency.FullName))
            .Select(x => $"{x.Type.FullName} -> {x.Dependency.FullName}")
            .Distinct()
            .Order()
            .ToArray();

        taps.ShouldNotBeEmpty("The taps are the types named *Tap or *Taps");
        violations.ShouldBe(TapsUsingMoreOfCore.Order().ToArray(),
            "A tap copies audio into capture: it uses ICaptureWriter, SourceId, CaptureFormat and OwnVoiceInput only. Take " +
            "what's been fixed off the list; don't add to it.");
    }

    [Fact]
    public void NoNewVolatileFields()
    {
        using var core = AssemblyDefinition.ReadAssembly(CoreAssembly.Location);
        using var extension = ReadExtension();

        var violations = core.MainModule.Types.Where(t => IsCore(t.Namespace))
            .Concat(ExtensionTypes(extension))
            .SelectMany(AllTypes)
            .SelectMany(t => t.Fields.Where(IsVolatile).Select(f => $"{t.FullName}.{f.Name}"))
            .Distinct()
            .Order()
            .ToArray();

        violations.ShouldBe(VolatileFields.Order().ToArray(),
            "Don't use volatile: use a plain field, or a lock. Take what's been fixed off the list; don't add to it.");
    }

    /// <summary>The module a namespace is in: Core's namespaces one level down. Null outside them.</summary>
    static string? ModuleOf(string ns)
    {
        if (!ns.StartsWith($"{Core}.", StringComparison.Ordinal))
        {
            return null;
        }

        var module = string.Join(".", ns.Split('.').Take(3));
        return Shared.Contains(module) ? null : module;
    }

    /// <summary>Whether a type in <paramref name="module"/> may use a type in the namespace <paramref name="dependency"/>.</summary>
    static bool IsAllowed(string module, string dependency) =>
        ModuleOf(dependency) is not { } other // Outside Core, or shared
        || other == module
        || dependency == $"{other}.Messages"
        || dependency.StartsWith($"{other}.Messages.", StringComparison.Ordinal);

    /// <summary>
    /// Every type <paramref name="type"/> (and the types nested in it) uses: the outermost type, for a nested one.
    /// </summary>
    static IEnumerable<TypeReference> Dependencies(TypeDefinition type)
    {
        var found = new Dictionary<string, TypeReference>();

        void Add(TypeReference? reference)
        {
            switch (reference)
            {
                case null or GenericParameter:
                    return;
                case GenericInstanceType generic:
                    Add(generic.ElementType);
                    foreach (var argument in generic.GenericArguments)
                    {
                        Add(argument);
                    }

                    return;
                case TypeSpecification specification: // Arrays, pointers, by-refs, modifiers
                    Add(specification.ElementType);
                    return;
            }

            var outermost = reference;
            while (outermost.DeclaringType is not null)
            {
                outermost = outermost.DeclaringType;
            }

            found.TryAdd($"{outermost.Scope?.Name}/{outermost.FullName}", outermost);
        }

        void AddAttributes(Mono.Cecil.ICustomAttributeProvider provider)
        {
            foreach (var attribute in provider.CustomAttributes)
            {
                Add(attribute.AttributeType);
            }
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
                    foreach (var p in m.Parameters)
                    {
                        Add(p.ParameterType);
                    }

                    if (m is GenericInstanceMethod g)
                    {
                        foreach (var a in g.GenericArguments)
                        {
                            Add(a);
                        }
                    }

                    break;
            }
        }

        void Walk(TypeDefinition t)
        {
            AddAttributes(t);
            Add(t.BaseType);
            foreach (var i in t.Interfaces)
            {
                Add(i.InterfaceType);
            }

            foreach (var g in t.GenericParameters)
            {
                foreach (var c in g.Constraints)
                {
                    Add(c.ConstraintType);
                }
            }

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

            foreach (var e in t.Events)
            {
                Add(e.EventType);
            }

            foreach (var m in t.Methods)
            {
                AddAttributes(m);
                Add(m.ReturnType);
                foreach (var p in m.Parameters)
                {
                    Add(p.ParameterType);
                }

                foreach (var g in m.GenericParameters)
                {
                    foreach (var c in g.Constraints)
                    {
                        Add(c.ConstraintType);
                    }
                }

                if (!m.HasBody)
                {
                    continue;
                }

                foreach (var v in m.Body.Variables)
                {
                    Add(v.VariableType);
                }

                foreach (var instruction in m.Body.Instructions)
                {
                    if (instruction.Operand is MemberReference member)
                    {
                        AddMember(member);
                    }
                }
            }

            foreach (var nested in t.NestedTypes)
            {
                Walk(nested);
            }
        }

        Walk(type);
        return found.Values;
    }

    static bool IsSealedImmutableRecord(Type type)
    {
        // A record class has a compiler-made EqualityContract, and a record struct a PrintMembers
        var isRecord = type.IsValueType
            ? type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) is not null
            : type.GetProperty("EqualityContract", BindingFlags.NonPublic | BindingFlags.Instance) is not null;
        // Abstract, for a message that carries one of several kinds (a participant on a frequency, or on a line). A
        // struct is sealed.
        if (!(type.IsSealed || type.IsAbstract) || !isRecord)
        {
            return false;
        }

        // Every property is read-only or init-only, and every field is read-only
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return properties.All(p => p.SetMethod is null || IsInitOnly(p.SetMethod)) && fields.All(f => f.IsInitOnly);
    }

    static bool IsInitOnly(MethodInfo setter) => setter.ReturnParameter.GetRequiredCustomModifiers()
        .Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    static bool IsCore(string ns) => ns == Core || ns.StartsWith($"{Core}.", StringComparison.Ordinal);

    /// <summary>The extension's own top-level types: not Core's, nor those of the libraries merged into it.</summary>
    static IEnumerable<TypeDefinition> ExtensionTypes(AssemblyDefinition assembly) => assembly.MainModule.Types
        .Where(t => (t.Namespace == "VSCSExtension" || t.Namespace.StartsWith("VSCSExtension.", StringComparison.Ordinal))
                    && !IsCore(t.Namespace));

    static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type) => [type, ..type.NestedTypes.SelectMany(AllTypes)];

    /// <summary>The vatSys, AFV or Mumble assembly a type is in, or null if it's in none of them.</summary>
    static string? AssemblyOf(TypeReference type) =>
        type.Scope is AssemblyNameReference { Name: var name }
        && (VatSysAssemblies.Contains(name) || AfvAndMumbleAssemblies.Contains(name))
            ? name
            : null;

    /// <summary>
    /// Whether a type of the extension may use <paramref name="assembly"/>: vatSys's in VSCSExtension.VatSys, and AFV's
    /// and Mumble's in its Attachments and VatSysBridge.
    /// </summary>
    static bool MayReference(TypeDefinition type, string assembly)
    {
        const string adapters = "VSCSExtension.VatSys";
        const string attachments = $"{adapters}.Attachments";
        var ns = type.Namespace;
        var inAdapters = ns == adapters || ns.StartsWith($"{adapters}.", StringComparison.Ordinal);
        var inAttachments = ns == attachments || ns.StartsWith($"{attachments}.", StringComparison.Ordinal)
                            || type.FullName == $"{adapters}.VatSysBridge";
        return AfvAndMumbleAssemblies.Contains(assembly) ? inAttachments : inAdapters;
    }

    static bool IsVolatile(FieldDefinition field) => field.FieldType is RequiredModifierType
    {
        ModifierType.FullName: "System.Runtime.CompilerServices.IsVolatile",
    };

    /// <summary>
    /// The extension's assembly, as built most recently: by the IDE (bin), or by the build script (.fallout), which
    /// builds it before it runs the tests. The tests don't build it, as that needs vatSys.
    /// </summary>
    static AssemblyDefinition ReadExtension()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "source", "VSCSExtension.slnx")))
        {
            root = root.Parent;
        }

        root.ShouldNotBeNull("Cannot find the repository from the tests' folder");
        var built = new[]
            {
                Path.Combine(root.FullName, "source", "VSCSExtension", "bin", "Debug", "net472", "VSCSExtension.dll"),
                Path.Combine(root.FullName, "source", "VSCSExtension", "bin", "Release", "net472", "VSCSExtension.dll"),
                Path.Combine(root.FullName, ".fallout", "temp", "build", "extension", "VSCSExtension.dll"),
            }
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        built.ShouldNotBeNull("Build the extension (VSCSExtension) first: these tests read its assembly");
        return AssemblyDefinition.ReadAssembly(built);
    }
}
