# VSCS Extension: current structure (draft for the refactor)

How the code fits together today: who depends on whom, how changes travel, and where the coupling is. It is a map
of the code as it stands, not of how it should be. [ARCHITECTURE.md](ARCHITECTURE.md) has the features, the UI protocol
and the constraints, and this does not repeat them.

The last section, [Target](#target), is for you to fill in.

## Projects

| Project | Targets | References | Holds |
|---|---|---|---|
| `VSCSExtension.Core` | net472, net10.0 | no vatSys | The features, the provider interfaces, `RemoteHub` (the UI protocol), `IMessageBus` |
| `VSCSExtension` | net472 | Core, vatSys, NAudio, CefSharp, the VatSysExtensions host | The composition root, the vatSys providers, the hooks, the web server, the windows |
| `VSCSExtension.Tests` | net10.0 | Core | Tests of Core, with fakes of the providers |
| `ui` | React, Vite | | One zustand store, which is also the WebSocket client's dispatcher |

The rule *Core never references vatSys* holds and is enforced by the project references. Nothing enforces any other
rule about what may reference what.

## Who depends on whom

Constructor dependencies, and objects one creates or reaches into (dashed lines). Interfaces are shown by the vatSys
class registered for them.

```mermaid
flowchart LR
    subgraph Ext["VSCSExtension (vatSys side)"]
        Extension
        WebServer
        RemoteAccess
        VatSysHooks
        HandoffMonitor
        InputPoller["InputPoller / KeybindInjector"]
        AudioHook["AudioHook / CoordHook / MicHook"]
        ChatWindow[FrequencyChatWindow]
        WindowCtl[VscsWindowController]
        Providers["VatSys*Provider<br/>(coordination, radio, session,<br/>selected pilot, audio settings)"]
    end

    subgraph Core["VSCSExtension.Core"]
        RemoteHub
        CoordinationService
        CallHistory
        PlaybackService
        AlertService
        AfkService
        AudioEffects
        Bus[(IMessageBus)]
    end

    WebServer --> RemoteHub
    RemoteAccess -. "Func&lt;WebServer&gt; (cycle)" .-> WebServer
    RemoteHub --> CoordinationService & Providers & PlaybackService & AfkService & AlertService & AudioEffects & WindowCtl & RemoteAccess
    RemoteHub -. owns .-> CallHistory
    RemoteHub --> Bus

    CoordinationService --> Providers
    PlaybackService --> Providers & CoordinationService & Bus
    AlertService --> Providers & Bus
    AfkService --> Bus
    AudioEffects --> Providers & CoordinationService & PlaybackService & AlertService

    VatSysHooks --> PlaybackService & AlertService & AudioEffects & Bus
    VatSysHooks -. creates .-> AudioHook & HandoffMonitor & InputPoller
    AudioHook -. "Finalizer, Replayer,<br/>CoordRecorder, OwnTx" .-> PlaybackService
    AudioHook --> Bus
    HandoffMonitor -. "Settings, Tones.Play" .-> AlertService
    InputPoller -. "PlayLatest, Pause, Resume,<br/>UpdateBindings" .-> PlaybackService

    Extension -. "creates, starts" .-> WebServer & VatSysHooks & ChatWindow & WindowCtl
    ChatWindow --> Providers
    ChatWindow -. "vatSys statics<br/>(Network, MMI)" .-> vatSys((vatSys))
    Providers --> vatSys
```

What this shows:

- **`RemoteHub` depends on every feature.** It takes 14 constructor arguments. It also holds state that belongs to no
  feature: the call history, which UIs are holding PTT, and the input level meter.
- **`AudioEffects` depends on four services** only to work out whether the radio is busy (`RadioBusy`, below).
- **`VatSysHooks` reaches inside `PlaybackService`.** It wires `PlaybackService`'s internals (`Finalizer`, `Replayer`,
  `CoordRecorder`, `OwnTx`, and the `Enable*` and `Disable` methods) to vatSys's audio, and calls the feature methods
  directly.
- **`FrequencyChatWindow` skips the providers** and uses vatSys's statics itself, apart from the stations.

## How changes travel: four mechanisms

There are four ways for code to say that something happened, and they are mixed even within one feature.

### 1. C# events with no payload, then a getter

Most notifications are `event EventHandler` raised with `EventArgs.Empty`. The subscriber then calls a getter on the
publisher to find out what changed, so it has to hold a reference to the publisher. The events "can be raised on any
thread".

| Publisher | Events | Subscribers |
|---|---|---|
| `ICoordinationProvider` → `CoordinationService` | `LinesChanged` | `CoordinationService` → `RemoteHub` |
| `IRadioProvider` | `StationsChanged`, `TransmittingChanged` | `RemoteHub`, `PlaybackService`, `AlertService`, `FrequencyChatWindow` |
| `ISessionProvider` | `SessionChanged` | `RemoteHub` |
| `ISelectedPilotProvider` | `SelectedPilotChanged` | `RemoteHub` |
| `IAudioSettings` | `KeysChanged`, `DevicesChanged`, `InputLevel(double)` | `RemoteHub`, `InputLevelMeter` |
| `IDesktopWindow` | `FullscreenChanged`, `MiniChanged`, `AlwaysOnTopChanged` (these carry a `bool`) | `RemoteHub` |
| `PlaybackService` | `StateChanged`, `RecordingsChanged`, `SettingsChanged` | `RemoteHub` |
| `ClipStore` | `Changed` | `PlaybackService` |
| `AlertService` | `BlockedChanged`, `SettingsChanged` | `RemoteHub` |
| `AudioEffects` | `SettingsChanged` | `RemoteHub` |
| `CallHistory` | `Changed` | `RemoteHub` |
| `RemoteHub` | `Broadcast(string)`, `Send(ids, string)` | `WebServer` |

### 2. `IMessageBus`

Messages are queued and handled later, one at a time and in order, on the bus's own loop. Only five message types use
it:

| Message | Publisher | Subscribers |
|---|---|---|
| `IncomingTransmissionStarted` | `ClipRecorder` (on an audio thread) | `PlaybackService` (stops a replay) |
| `LineSpeechStarted` | `CoordRecorder` | `PlaybackService` |
| `BlockingStarted`, `BlockingEnded` | `ReceiverTap` (on an audio thread) | `AlertService` |
| `AfkChanged` | `AfkService` | `PlaybackService`, `RemoteHub` |

### 3. Direct calls that report what happened

- `VatSysHooks`, on vatSys's `AFV.Disconnected` and `Network.Disconnected`, calls `playback.OnAfvDisconnected()`,
  `playback.OnNetworkDisconnected()` and `alerts.Reset()`.
- `HandoffMonitor` calls `alerts.Tones.Play(...)` and reads `alerts.Settings`.
- `AudioEffects.UpdateSettings` calls `alerts.Tones.Play(Quack)`.
- `RemoteHub` calls `CallHistory.NoteDialled` before `Call`, and `CallHistory.Update(lines)` on each `LinesChanged`.

### 4. Timers that poll

| Timer | Interval | Does |
|---|---|---|
| `PlaybackService` | 200 ms | Raises `StateChanged` (the replay position) |
| `AlertService` | 200 ms | Raises `BlockedChanged` **every tick, whether or not anything changed** |
| `AfkService` | timer | Follows vatSys's Request Break |
| `AudioEffects` | timer | Polls `RadioBusy` from five sources: replaying, a tone playing, receiving, transmitting, line audio and connected lines |
| `VatSysHooks` | 250 ms | Ticks the three audio hooks |

`RemoteHub.EmitIfChanged` makes up for the polled events: it serializes each payload to JSON and drops it if the
JSON is the same as the last one sent.

Other plugins' messages go through MediatR, which is a fifth mechanism, but it stays at the edge and nothing inside
uses it.

## Threads

| Thread | Runs |
|---|---|
| vatSys's UI thread | vatSys's events, and so every provider's `...Changed`. `VatSysThread.Run` sends commands here |
| Web server socket threads | `RemoteHub.HandleMessage`, so every command |
| Bus loop (thread pool) | Bus subscribers |
| Timer threads | The polls above, and the events they raise |
| NAudio / AFV audio threads | The taps and recorders. They only publish to the bus |

A `RemoteHub` handler can therefore run on any of the first four threads, and so can `Broadcast`. Each Core service
protects its own state with its own lock.

## Two flows, end to end

### Pressing a line key

```mermaid
sequenceDiagram
    participant UI as UI (store.ts)
    participant WS as WebServer
    participant Hub as RemoteHub
    participant CS as CoordinationService
    participant P as VatSysCoordinationProvider
    participant V as vatSys (UI thread)
    participant CH as CallHistory

    UI->>WS: invoke coordination_call {provider,id}
    WS->>Hub: HandleMessage (socket thread)
    Hub->>CH: NoteDialled(key)
    Hub->>CS: Call(key)
    CS->>P: Call(id)
    P->>V: VatSysThread.Run(line.Call)
    Hub-->>UI: response ok
    V-->>P: line.StateChanged
    P-->>CS: LinesChanged (C# event)
    CS-->>Hub: LinesChanged (C# event)
    Hub->>CS: GetLines(), GetTabs()
    Hub-->>WS: Broadcast coordination:lines, coordination:tabs
    Hub->>CH: Update(lines)
    CH-->>Hub: Changed (C# event)
    Hub-->>WS: Broadcast calls:history
    WS-->>UI: events → store switch → setState
```

### A transmission arrives during a replay

```mermaid
sequenceDiagram
    participant AFV as AFV receiver (audio thread)
    participant Rec as AudioHook / ClipRecorder
    participant Bus as IMessageBus
    participant PS as PlaybackService
    participant Hub as RemoteHub
    participant UI

    AFV->>Rec: samples
    Rec->>Bus: Publish IncomingTransmissionStarted
    Bus->>PS: handler (bus loop): stop the replay, if the settings say so
    Note over PS: next 200 ms tick
    PS-->>Hub: StateChanged (C# event, timer thread)
    Hub->>PS: GetState()
    Hub-->>UI: playback:state (if the JSON differs)
```

The same kind of fact, "something happened that a feature cares about", arrives by the bus in the first half and by a
timer and a C# event in the second.

## Where the coupling hurts

1. **`RemoteHub` is the hub of everything.** It holds 14 dependencies, a 42-case command switch, the event names and
   `StateSnapshot`, and state of its own (call history, PTT holders, meter). Adding a feature means changing
   `RemoteHub` (constructor, `Commands`, `Events`, `StateSnapshot`, `Invoke`, handlers, `Dispose`) and also
   `types.ts` and `store.ts` in the UI.
2. **There are four ways to report a change.** C# events, the bus, direct calls and polling are mixed, even within
   one feature (Playback uses all four).
3. **Events say *that*, not *what*.** A subscriber must hold the publisher and call back into it, so following an
   event becomes a dependency on the publisher.
4. **Some "changed" events are polls.** `AlertService.BlockedChanged` fires five times a second regardless, and
   `RemoteHub` deduplicates by comparing JSON strings.
5. **Derived state is polled instead of computed from facts.** `AudioEffects.RadioBusy` asks four services, five
   times a second, instead of following the facts: transmitting, receiving, replaying, tone playing, line connected.
6. **`PlaybackService` exposes its internals** (`Finalizer`, `Replayer`, `CoordRecorder`, `OwnTx`, `Enable*`) so that
   `VatSysHooks` can wire them.
7. **`VatSysHooks` is a second composition root**, inside a service. It creates hooks, `WindowsMedia`,
   `HandoffMonitor`, `InputPoller` and `KeybindInjector`, and holds feature logic: `PlayPauseLatest` is SAY AGAIN's
   rule, which the UI also implements.
8. **`Extension` is both the composition root and the window manager.** It holds the menu items, the built-in VSCS
   toggle, the browser and chat windows' lifecycles, and the start order, in about 400 lines.
9. **`RemoteAccess` and `WebServer` depend on each other**, through a `Func<WebServer>`.
10. **`FrequencyChatWindow` uses vatSys's statics directly** (`Network`, `MMI`) instead of providers, so its logic
    cannot be tested.
11. **The UI protocol's names are strings in two places.** They are C# constants and TypeScript `switch` cases, with
    nothing checking that they match. `store.ts` is state, the command helpers and the event dispatcher in one, and
    seven components call `transport` directly as well.

## What works, and should be kept

- Core has no vatSys references, and is tested. The providers (`ICoordinationProvider`, `IRadioProvider`, …) are
  real seams.
- `IMessageBus`'s semantics: publishing never blocks, delivery is ordered on one loop, a failing subscriber is
  isolated, and subscriptions are disposable. This suits audio-thread publishers.
- `TimeProvider` is injected everywhere, so time can be controlled in the tests.
- Backend commands each do one thing, and the UI chooses which.
- Startup is undone by a stack of stop actions (`Extension`, `VatSysHooks`).
- Each event to the UI carries the whole new value, so every UI converges.

## Questions for the target

Answers to these will shape the refactor:

1. **Facts or state?** Should bus messages be facts (`TransmittingStarted`, `LineConnected`) or whole new state
   (`LinesChanged(lines)`), or facts inside Core and state at the edge to the UI?
2. **Should the hub subscribe generically?** For example, features publish `UiStateChanged<T>` (or each message is
   tagged for the UI) and an adapter maps messages to WebSocket events, so `RemoteHub` stops knowing every feature.
3. **How should commands work?** Should they also go through a dispatcher (a command type and a handler per feature,
   with a request/response result), or stay as direct calls from a thin router?
4. **Which thread should subscribers run on?** Is one bus loop enough, or do some subscribers need vatSys's UI thread
   (a `VatSysThread`-dispatching subscription)?
5. **What should a client get when it connects?** Should each feature contribute its part of the snapshot (for
   example, an `IUiStateContributor`) instead of one `StateSnapshot` record?
6. **Should providers publish to the bus** instead of raising C# events, so that `ICoordinationProvider` has no
   `event`?
7. **Can the bus be relied on to stay in-process**, or might a second coordination provider (WebRTC) or a remote UI
   ever sit on the other side of it?
8. **Is MediatR to stay only for other plugins' messages**, or should it go, or replace `IMessageBus`?

## Target

*(To fill in: the components and what each owns, the messages with their publishers and subscribers, the rules about
what may reference what, and the two flows above as they should be.)*
