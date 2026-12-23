using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Shouldly;

namespace VSCSExtension.Tests;

/// <summary>
/// The code conventions that .editorconfig can't express, checked in the source:
/// <list type="number">
/// <item>No conditional returns: <c>return x ? a : b</c>, or a method or local function whose expression body is one.
/// Use an if statement.</item>
/// <item>No unsafe code or memory-model tricks: <c>unsafe</c>, <c>fixed</c>, <c>stackalloc</c>, <c>Volatile</c>,
/// <c>Thread.VolatileRead</c>, <c>Thread.VolatileWrite</c> and <c>Thread.MemoryBarrier</c>. Use a plain field, or a
/// lock. (ArchitectureTests checks the <c>volatile</c> fields.)</item>
/// <item>No C# events in Core: modules tell each other what happened with messages on the bus.</item>
/// <item>Bools are named as facts: a field, property, parameter, local, tuple element, or method declared as
/// <c>bool</c> starts with Is, Has, Did, Should, Can, ... (<c>IsReceiving</c>, <c>hasRecordings</c>), not a verb or a
/// participle. A method may also start with Try.</item>
/// <item>No bool parameters on methods: a bool that switches what a method does means two methods
/// (<c>BeginTransmitting</c> and <c>EndTransmitting</c>, not <c>SetTransmitting(bool)</c>). Constructors and records
/// may take bools: they are data.</item>
/// </list>
/// Rules 4 and 5 read the syntax, so they see only what is declared <c>bool</c> (or <c>bool?</c>), not <c>var</c>, and
/// they skip overrides and explicit interface implementations, whose names are someone else's.
/// </summary>
/// <remarks>
/// A rule that the code breaks today lists where. The lists only shrink: once something is fixed it must come off its list,
/// and anything new that breaks a rule fails the test.
/// </remarks>
public sealed partial class CodeStyleTests
{
    // Rule 1's violations today, as "file: member"
    static readonly string[] ConditionalReturns =
    [
        "VSCSExtension.Core/Alerts/AlertPlayer.cs: AlertPlayer",
        "VSCSExtension.Core/Alerts/AlertPlayer.cs: LengthOf",
        "VSCSExtension.Core/Alerts/AlertPlayer.cs: QuackSamples",
        "VSCSExtension.Core/Alerts/AlertSettings.cs: HandoffRepeat",
        "VSCSExtension.Core/Atis/AtisFrequencies.cs: FromNetwork",
        "VSCSExtension.Core/Audio/EffectsSettings.cs: MediaResumeDelay",
        "VSCSExtension.Core/AudioProcessing/OpusCodec.cs: FirstNeeded",
        "VSCSExtension.Core/Capture/CallBleed.cs: Overlap",
        "VSCSExtension.Core/Capture/CaptureProcessor.cs: WithoutAtises",
        "VSCSExtension.Core/Capture/LineCallAssembler.cs: LastActivity",
        "VSCSExtension.Core/Coordination/CoordinationService.cs: GetProvider",
        "VSCSExtension.Core/Messaging/MessageBus.cs: SubscriptionsTo",
        "VSCSExtension.Core/Playback/Audio/ClipStore.cs: Limit",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetBool",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetEnum",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetLong",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetNumber",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetOptionalString",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetSettings",
        "VSCSExtension.Core/Remote/RemoteHub.cs: GetString",
        "VSCSExtension.Tests/ArchitectureTests.cs: AssemblyOf",
        "VSCSExtension.Tests/ArchitectureTests.cs: MayReference",
        "VSCSExtension.Tests/ArchitectureTests.cs: ModuleOf",
        "VSCSExtension.Tests/Fakes.cs: GetLines",
        "VSCSExtension/Hosting/WebListeners.cs: Start",
        "VSCSExtension/VatSys/Input/InputBinding.cs: Parse",
        "VSCSExtension/VatSys/PositionIds.cs: FindByFrequency",
        "VSCSExtension/VatSys/PositionIds.cs: Hz",
        "VSCSExtension/VatSys/PositionIds.cs: IdOf",
        "VSCSExtension/VatSys/PositionIds.cs: NullIfBlank",
        "VSCSExtension/VatSys/PositionIds.cs: Sectors",
        "VSCSExtension/VatSys/VatSysAtisProvider.cs: Place",
        "VSCSExtension/VatSys/VatSysAudioSettings.cs: Devices",
        "VSCSExtension/VatSys/VatSysAudioSettings.cs: Engine",
        "VSCSExtension/VatSys/VatSysAudioSettings.cs: GetCoordinationVolume",
        "VSCSExtension/VatSys/VatSysAudioSettings.cs: GetEngineVolume",
        "VSCSExtension/VatSys/VatSysAudioSettings.cs: PairId",
        "VSCSExtension/VatSys/VatSysAudioSettings.cs: Pairs",
        "VSCSExtension/VatSys/VatSysBridge.cs: GetAfvInputMix",
        "VSCSExtension/VatSys/VatSysBridge.cs: GetAtisBotCallsigns",
        "VSCSExtension/VatSys/VatSysBridge.cs: GetMumbleInputMix",
        "VSCSExtension/VatSys/VatSysBridge.cs: MapInputAsync",
        "VSCSExtension/VatSys/VatSysBridge.cs: Validate",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateAdditionalFrequencies",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateAlertSound",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateAtisMonitor",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateCoord",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateMic",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateMicMixer",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateRequestBreak",
        "VSCSExtension/VatSys/VatSysBridge.cs: ValidateSwitchTransmit",
        "VSCSExtension/VatSys/VatSysCoordinationProvider.cs: GetLine",
        "VSCSExtension/VatSys/VatSysCoordinationProvider.cs: KeyText",
        "VSCSExtension/VatSys/VatSysCoordinationProvider.cs: Max",
        "VSCSExtension/VatSys/VatSysCoordinationProvider.cs: VatSysCoordinationProvider",
        "VSCSExtension/VatSys/VatSysMainForm.cs: Get",
        "VSCSExtension/VatSys/VatSysRadioProvider.cs: GetFrequency",
        "VSCSExtension/VatSys/VatSysRadioProvider.cs: NetworkFrequency",
        "VSCSExtension/VatSys/VatSysRadioProvider.cs: PrimaryFrequency",
        "VSCSExtension/VatSys/VatSysRadioProvider.cs: VatSysRadioProvider",
        "VSCSExtension/Windows/RadioMessagesWindow.cs: CallsignOf",
        "VSCSExtension/Windows/VscsWindowController.cs: GetWindow",
    ];

    static readonly string[] BannedThreadMembers = ["VolatileRead", "VolatileWrite", "MemoryBarrier"];

    // Rules 3, 4 and 5's violations today are in CodeStyleTests.Violations.cs

    // Types that implement a library's interface, whose member and parameter names are the library's: rules 4 and 5
    // leave them alone. Not a list of violations: it is for types whose names nobody here can change.
    static readonly string[] LibraryHandlers =
    [
        // CefSharp's IKeyboardHandler and IContextMenuHandler
        "FullscreenKeyboardHandler",
        "NoContextMenuHandler",
    ];

    // What a bool's name starts with: a fact about now (or what just happened, or what should happen)
    static readonly string[] FactPrefixes = ["Is", "Are", "Has", "Have", "Did", "Does", "Should", "Can", "Could", "Will", "Must"];

    [Fact]
    public void Rule1_NoConditionalReturns()
    {
        var violations = SourceFiles()
            .SelectMany(file => file.Root.DescendantNodes()
                .Where(IsConditionalReturn)
                .Select(node => $"{file.Path}: {MemberOf(node)}"))
            .Order()
            .ToArray();

        violations.ShouldBe(ConditionalReturns.Order().ToArray(),
            "Don't return a conditional expression (return x ? a : b): use an if statement. Take what's been fixed off " +
            "the list; don't add to it.");
    }

    [Fact]
    public void Rule2_NoUnsafeCode_NorMemoryModelTricks()
    {
        var violations = SourceFiles()
            .SelectMany(file => file.Root.DescendantNodesAndTokens()
                .Where(IsUnsafe)
                .Select(x => $"{file.Path}:{x.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {x}"))
            .ToArray();

        violations.ShouldBeEmpty(
            "Don't use unsafe, fixed, stackalloc, Volatile or Thread's memory barriers: use a plain field, or a lock.");
    }

    [Fact]
    public void Rule3_NoCSharpEventsInCore()
    {
        var violations = SourceFiles()
            .Where(file => file.Path.StartsWith("VSCSExtension.Core/", StringComparison.Ordinal))
            .SelectMany(file => file.Root.DescendantNodes()
                .SelectMany(EventNames)
                .Select(name => $"{file.Path}: {name}"))
            .Order()
            .ToArray();

        violations.ShouldBe(CoreEvents.Order().ToArray(),
            "Don't declare C# events in Core: publish a message on the IMessageBus. Take what's been fixed off the list; " +
            "don't add to it.");
    }

    [Fact]
    public void Rule4_BoolsAreNamedAsFacts()
    {
        var violations = SourceFiles()
            .SelectMany(file => file.Root.DescendantNodes()
                .Where(node => !IsInLibraryHandler(node))
                .SelectMany(BoolDeclarations)
                .Where(declaration => !declaration.IsNamedAsFact)
                .Select(declaration => $"{file.Path}: {declaration.Where}.{declaration.Name}"))
            .Order()
            .ToArray();

        violations.ShouldBe(BoolNames.Order().ToArray(),
            "Name a bool as a fact, starting with Is, Has, Did, Should, Can, ... (IsReceiving, not Receive or received). " +
            "Take what's been fixed off the list; don't add to it.");
    }

    [Fact]
    public void Rule5_NoBoolParametersOnMethods()
    {
        var violations = SourceFiles()
            .SelectMany(file => file.Root.DescendantNodes()
                .OfType<ParameterSyntax>()
                .Where(parameter => IsBool(parameter.Type)
                    && MethodOf(parameter) is { } method
                    && !IsTheory(method)
                    && !IsInheritedParameter(parameter)
                    && !IsInLibraryHandler(parameter))
                .Select(parameter => $"{file.Path}: {NameOf(MethodOf(parameter)!)}({parameter.Identifier.ValueText})"))
            .Order()
            .ToArray();

        violations.ShouldBe(BoolParameters.Order().ToArray(),
            "Don't switch what a method does with a bool parameter: write a method for each (BeginTransmitting and " +
            "EndTransmitting, not SetTransmitting(bool)). Take what's been fixed off the list; don't add to it.");
    }

    static IEnumerable<string> EventNames(SyntaxNode node) => node switch
    {
        EventFieldDeclarationSyntax field => field.Declaration.Variables
            .Select(variable => $"{TypeOf(node)}.{variable.Identifier.ValueText}"),
        EventDeclarationSyntax declaration => [$"{TypeOf(node)}.{declaration.Identifier.ValueText}"],
        _ => [],
    };

    /// <summary>The bools that <paramref name="node"/> declares: where (its type, or its member), and their names.</summary>
    static IEnumerable<(string Where, string Name, bool IsNamedAsFact)> BoolDeclarations(SyntaxNode node)
    {
        switch (node)
        {
            case FieldDeclarationSyntax field when IsBool(field.Declaration.Type):
                foreach (var variable in field.Declaration.Variables)
                {
                    yield return (TypeOf(node), variable.Identifier.ValueText, IsFact(variable.Identifier.ValueText));
                }

                break;
            case PropertyDeclarationSyntax property when IsBool(property.Type) && !IsInherited(property):
                yield return (TypeOf(node), property.Identifier.ValueText, IsFact(property.Identifier.ValueText));
                break;
            case MethodDeclarationSyntax method when IsBool(method.ReturnType) && !IsInherited(method):
                yield return (TypeOf(node), method.Identifier.ValueText, IsFactMethod(method.Identifier.ValueText));
                break;
            case LocalFunctionStatementSyntax function when IsBool(function.ReturnType):
                yield return (
                    MemberOf(node.Parent!),
                    function.Identifier.ValueText,
                    IsFactMethod(function.Identifier.ValueText));
                break;
            case ParameterSyntax parameter when IsBool(parameter.Type) && !IsInheritedParameter(parameter):
                yield return (MemberOf(node), parameter.Identifier.ValueText, IsFact(parameter.Identifier.ValueText));
                break;
            case LocalDeclarationStatementSyntax local when IsBool(local.Declaration.Type):
                foreach (var variable in local.Declaration.Variables)
                {
                    yield return (MemberOf(node), variable.Identifier.ValueText, IsFact(variable.Identifier.ValueText));
                }

                break;
            case DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax designation } declaration
                when IsBool(declaration.Type):
                yield return (MemberOf(node), designation.Identifier.ValueText, IsFact(designation.Identifier.ValueText));
                break;
            case TupleElementSyntax { Identifier.ValueText: { Length: > 0 } name } element when IsBool(element.Type):
                yield return (MemberOf(node), name, IsFact(name));
                break;
        }
    }

    /// <summary>Whether a bool's name starts with a fact prefix (in either case) and a capital: isHeld, _isHeld, IsHeld.</summary>
    static bool IsFact(string name) => FactPrefixes.Any(prefix => HasWordPrefix(name, prefix));

    /// <summary>Whether a bool method's name is a fact, or a Try method's (TryGetLine).</summary>
    static bool IsFactMethod(string name) => IsFact(name) || HasWordPrefix(name, "Try");

    static bool HasWordPrefix(string name, string word)
    {
        name = name.TrimStart('_', '@');
        return name.Length > word.Length
            && name.StartsWith(word, StringComparison.OrdinalIgnoreCase)
            && char.IsUpper(name[word.Length]);
    }

    static bool IsBool(TypeSyntax? type) => type switch
    {
        PredefinedTypeSyntax predefined => predefined.Keyword.IsKind(SyntaxKind.BoolKeyword),
        NullableTypeSyntax nullable => IsBool(nullable.ElementType),
        _ => false,
    };

    /// <summary>Whether a member's name is dictated by a base type or an interface it implements explicitly.</summary>
    static bool IsInherited(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax method => method.Modifiers.Any(SyntaxKind.OverrideKeyword)
            || method.ExplicitInterfaceSpecifier is not null,
        PropertyDeclarationSyntax property => property.Modifiers.Any(SyntaxKind.OverrideKeyword)
            || property.ExplicitInterfaceSpecifier is not null,
        _ => false,
    };

    static bool IsInheritedParameter(ParameterSyntax parameter) =>
        parameter.Parent?.Parent is MemberDeclarationSyntax member && IsInherited(member);

    /// <summary>The method (or local function) whose parameter <paramref name="parameter"/> is. Null for others.</summary>
    static SyntaxNode? MethodOf(ParameterSyntax parameter) => parameter.Parent?.Parent switch
    {
        MethodDeclarationSyntax method => method,
        LocalFunctionStatementSyntax function => function,
        _ => null,
    };

    static string NameOf(SyntaxNode method) => method switch
    {
        MethodDeclarationSyntax declaration => $"{TypeOf(method)}.{declaration.Identifier.ValueText}",
        LocalFunctionStatementSyntax function => $"{MemberOf(method.Parent!)}.{function.Identifier.ValueText}",
        _ => "",
    };

    /// <summary>Whether <paramref name="node"/> is in one of the <see cref="LibraryHandlers"/>.</summary>
    static bool IsInLibraryHandler(SyntaxNode node) => LibraryHandlers.Contains(TypeOf(node));

    /// <summary>Whether a test method takes its parameters as data: an xUnit theory's bools are cases, not switches.</summary>
    static bool IsTheory(SyntaxNode method) =>
        method is MethodDeclarationSyntax declaration
        && declaration.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => attribute.Name.ToString() == "Theory");

    /// <summary>The type that <paramref name="node"/> is in.</summary>
    static string TypeOf(SyntaxNode node) =>
        node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText ?? "";

    static bool IsConditionalReturn(SyntaxNode node) => node switch
    {
        ReturnStatementSyntax { Expression: { } expression } => IsConditional(expression),
        MethodDeclarationSyntax { ExpressionBody: { } body } => IsConditional(body.Expression),
        LocalFunctionStatementSyntax { ExpressionBody: { } body } => IsConditional(body.Expression),
        _ => false,
    };

    static bool IsConditional(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression is ConditionalExpressionSyntax;
    }

    static bool IsUnsafe(SyntaxNodeOrToken item)
    {
        if (item.IsToken)
        {
            return item.IsKind(SyntaxKind.UnsafeKeyword);
        }

        return item.AsNode() switch
        {
            FixedStatementSyntax or StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax
                => true,
            MemberAccessExpressionSyntax { Expression: var type, Name.Identifier.ValueText: var member }
                => LastName(type) == "Volatile" || (LastName(type) == "Thread" && BannedThreadMembers.Contains(member)),
            _ => false,
        };
    }

    static string? LastName(ExpressionSyntax expression)
    {
        if (expression is MemberAccessExpressionSyntax access)
        {
            return access.Name.Identifier.ValueText;
        }

        if (expression is IdentifierNameSyntax identifier)
        {
            return identifier.Identifier.ValueText;
        }

        return null;
    }

    /// <summary>The name of the member (or local function) that <paramref name="node"/> is in.</summary>
    static string MemberOf(SyntaxNode node)
    {
        foreach (var ancestor in node.AncestorsAndSelf())
        {
            switch (ancestor)
            {
                case LocalFunctionStatementSyntax function:
                    return function.Identifier.ValueText;
                case MethodDeclarationSyntax method:
                    return method.Identifier.ValueText;
                case PropertyDeclarationSyntax property:
                    return property.Identifier.ValueText;
                case ConstructorDeclarationSyntax constructor:
                    return constructor.Identifier.ValueText;
                case BaseTypeDeclarationSyntax type:
                    return type.Identifier.ValueText;
            }
        }

        return "";
    }

    /// <summary>Every C# file in the projects, as its path from source/ and its syntax.</summary>
    static IEnumerable<(string Path, SyntaxNode Root)> SourceFiles()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "source", "VSCSExtension.slnx")))
        {
            root = root.Parent;
        }

        root.ShouldNotBeNull("The tests run from inside the repository");
        var source = Path.Combine(root.FullName, "source");

        return Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(source, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(part => part is "bin" or "obj" or "node_modules"))
            .Select(path => (path, CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(source, path))).GetRoot()));
    }
}
