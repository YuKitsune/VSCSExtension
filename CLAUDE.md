# VSCS Extension

A vatSys extension that replaces vatSys's VSCS with a VACS-style web UI. It drives vatSys's **own** frequencies and
hotlines/coldlines through vatSys's API, records frequencies for replay, and serves the UI to other devices.

<!-- Maintainers: keep this file short. Area-specific rules live in .claude/rules/ and load only for matching paths.
     Rules that a test or .editorconfig enforces are listed so Claude knows why a build fails, not re-explained. -->

## Stack

- C# (latest), .NET 10 SDK (`global.json`). `VSCSExtension.Core` targets `net472;net10.0`; `VSCSExtension` targets `net472`
  (it runs inside vatSys); tests target `net10.0`.
- Microsoft.Extensions.DependencyInjection and Logging, VatSysExtensions (hosting, plugin messaging over MediatR).
- NAudio and Concentus (Opus) for audio. CefSharp hosts the web UI in vatSys.
- UI: React + TypeScript + Vite + Tailwind in `source/ui`.
- Tests: xUnit v3, Shouldly, NSubstitute, Microsoft.Extensions.TimeProvider.Testing, Mono.Cecil (architecture tests).
- Build: Fallout (`dotnet fallout <target>`, or `.\build.cmd` / `./build.sh`).

## Layout

- `source/VSCSExtension.Core` — the domain. One folder per module (bounded context): `Afk`, `Alerts`, `Atis`, `Audio`,
  `Capture`, `Coordination`, `Playback`, `Radio`, `Remote`, ... Each has `<Name>Module.cs` (its DI registration), its
  services, the ports it needs (`I<Thing>Provider`), and `Messages/` (the only part other modules may use).
  Shared by all: `Messaging` (the bus), `AudioProcessing` (pure sample in/sample out), and Core's root.
- `source/VSCSExtension` — the adapters and composition root. `Extension.cs` wires everything; `VatSys/` is the only code
  that touches vatSys; `Hosting/` is the web server; `Windows/` the CefSharp windows; `Media/` Windows media APIs.
- `source/VSCSExtension.Tests` — tests of Core, plus `ArchitectureTests` and `CodeStyleTests`, which enforce the rules below.
- `source/ui` — the web UI. `build/` — the Fallout build.

## Commands

Run from the repo root.

- `dotnet tool restore` — once.
- `dotnet fallout Compile` — builds the UI and the extension (needs Windows; downloads vatSys if missing).
- `dotnet fallout Compile Test` — build, then test. The architecture tests read the most recently built extension
  assembly: after changing `source/VSCSExtension` they mean something only after a fresh `Compile`, and they fail
  if there is no build at all.
- `dotnet test source/VSCSExtension.Tests` — quick loop for Core-only changes.
- `dotnet fallout InstallExtension --profile-name "<profile>"` — install into vatSys to try it; **Reload** in vatSys's
  Extension Manager picks up a new build.
- `dotnet fallout InstallPlugin --profile-name "<Profile>"` — install into vatSys as a traditional plugin if the extension host isn't installed. Requires vatSys to restart.
- UI: in `source/ui`, `npm run typecheck` and `npm run build` (`Compile` also builds it).

A change is done when `Compile` and `Test` both pass with no new warnings, and you have said how you checked the
behaviour (a test, or what you did in vatSys). If you could not run something, say so.

## Architecture

- **Event-driven.** Modules never call each other. A module publishes a message on `IMessageBus`; any module subscribes.
  Commands from the UI arrive through `RemoteHub`, the only Core type allowed to depend on every module.
- **Ports and adapters.** Core defines what it needs from the outside as an interface in the module
  (`IRadioProvider`, `ICoordinationProvider`, ...). The extension implements it (`VatSysRadioProvider`). Core never
  references vatSys, CefSharp or WinForms. Coordination must stay swappable behind `ICoordinationProvider`.
- **The backend is mechanical; the UI owns UI.** Core and the hub know nothing of keys, presses, holds, pages, tabs, or
  display text. They expose state and single-purpose commands (`Play`, `Pause`, `Resume`, `Stop`); the UI decides which
  to call. A UI preference may be persisted in settings, but the backend never acts on it.
- **Configuration over special cases.** Don't hard-code particular frequencies, positions or stations as special; put
  them in settings and treat them like everything else.
- **Extend before adding.** A variant of an existing feature is an optional parameter on the existing path, not a new
  service, interface or hub command. Before adding a type, check whether an existing one with one more parameter does it.
- **Never send anything on the VATSIM network** (no FSD packets/PDUs). Extensions are not allowed to.

## The extension must leave vatSys as it found it

Stopping or reloading the extension (Extension Manager → Stop/Reload) must undo **everything** it did, so vatSys
works as though the extension was never loaded: event handlers unsubscribed, attachments to audio objects detached,
injected controls removed and layouts restored, hidden windows re-shown, changed fields and settings put back,
timers, threads and listeners stopped. See `.claude/rules/vatsys-adapters.md`; it applies to any change in
`source/VSCSExtension`.

## C# conventions

General .NET conventions apply (Microsoft's C# coding conventions and framework design guidelines). In this repo:

- **Dependency injection for everything.** Services take dependencies through the constructor (primary constructors are
  fine). No `new` of services, no service locator (`IServiceProvider` outside the composition root), no static mutable
  state. Each module registers itself in `<Name>Module.cs` with `AddModule<T>()`; `Extension.cs` only lists modules.
  Inject `TimeProvider` for time and `ILogger<T>` for logging.
- **No custom C# events in the backend.** Backend notifications are bus messages (see `.claude/rules/core-modules.md`).
  C# events are for UI/WinForms/WPF code and for subscribing to vatSys's own events. `CodeStyleTests` rule 3 fails
  on a new event in Core.
- **One behaviour per method.** No `bool` (or enum) parameter that switches what a method does: write two methods
  (`BeginTransmitting(id)` / `EndTransmitting()`, not `SetTransmitting(bool)`). An optional parameter that narrows the
  same behaviour (which station to transmit on) is fine. `CodeStyleTests` rule 5 fails on a new `bool` parameter on a
  method (constructors, records and `[Theory]` data are fine).
- **Bools are facts, not verbs.** Fields, properties, parameters, locals, tuple elements, and methods returning `bool`
  start with `Is`, `Has`, `Did`, `Should`, `Can`, `Will`, ... in the present tense: `IsReceiving`, `HasRecordings`,
  `ShouldRetry`, `IsAllowed(...)`; a bool method may also be `Try...`. Never a bare verb (`Transmit`) or participle
  (`started`, `enabled`). `CodeStyleTests` rule 4 checks everything declared `bool`. Much existing code breaks this
  (`RadioStation.Receive`, `AfkChanged.On`): don't copy it, and don't rename it unasked.
- **No unsafe code and no memory-model tricks** (`CodeStyleTests`, `ArchitectureTests`): no `unsafe`, `fixed`,
  `stackalloc`, `volatile`, `Volatile.*`, `Thread.VolatileRead`/`VolatileWrite`, `Thread.MemoryBarrier`. A plain field where a stale read is harmless;
  otherwise synchronise properly.
- **Synchronisation.** Use `SemaphoreSlim` when the critical section awaits, needs a timeout or cancellation, or limits
  concurrency (`WaitAsync` + `try`/`finally` `Release`). Use `lock` (on a private `readonly object`) only for short,
  synchronous sections that never await or call out to other components. Prefer the bus's single thread over
  locks: a subscriber never runs at the same time as another.
- **Async.** `async` all the way; no `.Result`, `.Wait()`, or `async void` (except UI event handlers). Pass
  `CancellationToken` through. Anything touching vatSys's UI goes through `VatSysThread`.
- **Disposal.** A type that subscribes, starts something, or holds a resource is `IDisposable` and undoes it in
  `Dispose`. The container disposes singletons in reverse order when the extension stops.
- **Style** (fails the build via `.editorconfig`): file-scoped namespaces, braces on every block, no redundant `private`.
  `CodeStyleTests` bans conditional returns (`return x ? a : b`): use an `if`.
- Types are `sealed` unless designed for inheritance; `internal` unless another assembly needs them. Prefer records for
  immutable data. Keep xmldoc short: say what a type or method does, not who calls it.
- Don't suppress warnings or analyzers, `#pragma` them off, or add to the "known violations" lists in
  `ArchitectureTests`, `CodeStyleTests` or `CodeStyleTests.Violations.cs`. Those lists only shrink: when you fix
  something on one, take it off. If a rule seems wrong for a case, stop and ask.

## Language (use these words in code, docs and UI)

- **Call**: only a ground-to-ground call on a hotline or coldline (a line call). Never a radio transmission.
- **Transmission**: radio traffic, incoming or outgoing. "Push to talk"/"PTT" only for vatSys's own PTT key; the backend
  says begin/end transmitting.
- **Recording**: something PLAY BACK lists (the UI text says "records").
- **Radio Messages**: the text chat with pilots (vatSys's own term).

## Working here

- Fix the cause, not the symptom. No sleeps or retries to paper over races, no catch-and-ignore, no reflection into
  vatSys where its public API does the job. If reflection is unavoidable, it lives in `VatSys/`, fails soft (logs and
  leaves vatSys alone) when vatSys changes, and is undone on stop.
- New behaviour in Core comes with tests (`<Type>Tests.cs`, using `ImmediateMessageBus` and the fakes in `Fakes.cs`).
- Read a neighbouring module before writing a new one, and follow it.
- Commits follow Conventional Commits (`feat:`, `fix:`, `refactor:`, ...): release-please builds the changelog from them.
