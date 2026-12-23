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
/// </list>
/// </summary>
/// <remarks>
/// A rule that the code breaks today lists where. The lists only shrink: once something is fixed it must come off its list,
/// and anything new that breaks a rule fails the test.
/// </remarks>
public sealed class CodeStyleTests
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
