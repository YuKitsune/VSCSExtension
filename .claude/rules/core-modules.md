---
paths:
  - "source/VSCSExtension.Core/**"
  - "source/VSCSExtension.Tests/**"
---

# Core modules

Core is the domain. It has no vatSys, CefSharp or WinForms references, and runs (and is tested) on any OS.

## Modules are bounded contexts

- A module is a folder: `<Name>Module.cs` (an `Add<Name>()` extension on `IServiceCollection` that calls
  `AddModule<T>()`), its services, its ports, and `Messages/`.
- A module may depend only on itself, Core's root, `Messaging`, `AudioProcessing`, and **other modules' `Messages`**
  (enforced by `ArchitectureTests`). To react to another module, subscribe to its messages; to ask it for something,
  it should already be publishing the state you need. Don't reach into its services.
- `Remote/RemoteHub` is the one adapter to the UI and the only type that may depend on every module.
- `AudioProcessing` is pure: samples in, samples out, nothing else in Core.
- A new feature that fits an existing module goes in it. A new module needs a reason a reviewer would accept.

## Messages are the events

- Notifications between modules are messages on `IMessageBus`, not C# events, callbacks, or direct calls.
- A message is a `sealed record` (or an `abstract record` base) in the module's `Messages/` folder, immutable, with
  data only (enforced by `ArchitectureTests`).
- Name a notification in the past tense for what happened in the domain: `LineCallStarted`, `RecordingCaptured`,
  `AfkChanged`, `RadioStationsChanged`. Name a request in the imperative: `PlayAlertTone`.
- Carry the facts the subscribers need, not the publisher's internals or UI concerns.
- `Publish` never waits; subscribers run later on the bus's thread, one at a time, in order. So a subscriber never runs
  concurrently with another, and you rarely need a lock for state touched only by subscribers.
- Keep each `Subscribe` result and dispose it in the service's `Dispose`.

## Services

- Constructor injection only. Depend on ports (`I<Thing>Provider`) and `IMessageBus`, `TimeProvider`,
  `ILogger<T>`, `ISettingsProvider<T>`. No statics, no `DateTime.Now`, no `Task.Delay` without the injected
  `TimeProvider`.
- A service that starts something implements `IStartable`, and undoes it in `Dispose`.
- Public methods are commands that each do one thing, named for what the system does, not the UI gesture:
  `BeginTransmitting(id)`, `EndTransmitting()`; not `Press`, `Toggle`, `Hold`, `SetPushToTalk(bool)`.
- State the UI needs is published (a `...Changed` message), so the UI can decide which command to send.
- Settings each module owns are a record behind `ISettingsProvider<T>`; changes publish `<Name>SettingsChanged`.

## Tests

- New behaviour in Core comes with tests in `source/VSCSExtension.Tests`, one class per type under test
  (`<Type>Tests.cs`).
- Use `ImmediateMessageBus` to make the bus synchronous, `FakeTimeProvider` for time, the fakes in `Fakes.cs`, and
  `SyntheticAudio` for audio; NSubstitute for ports; Shouldly for assertions.
- Name tests as a sentence describing the behaviour, words joined by underscores at the clauses:
  `TurningItOn_RequestsABreak_AndTurningItOff_EndsIt`, `ReadingAfk_NeverWaits_ForVatSysToSetRequestBreak`.
- Test through the public surface and the bus (publish a message in, assert on messages out), not private state.
- Never weaken an assertion, add a sleep, or add to the known-violations lists in `ArchitectureTests`/`CodeStyleTests`
  to make a test pass.
