# VSCS Extension: proposed architecture

A proposal, to discuss. It builds on [ARCHITECTURE-CURRENT.md](ARCHITECTURE-CURRENT.md), and keeps the features,
the constraints, and the decisions in [ARCHITECTURE.md](ARCHITECTURE.md) as they are.

## In short

1. **Modules talk through messages, not each other.** Each feature is a module that owns its state, reacts to
   messages on the bus, and publishes what happened. No module takes another module's service in its constructor.
2. **Messages are either facts or state.** A fact says what happened (`IncomingTransmissionStarted`). A state message
   carries the whole new value (`LinesChanged(lines)`). This replaces every "changed, now call my getter" C# event.
3. **Audio is captured in one pipeline, on one thread.** The vatSys taps only copy audio into a channel. One
   pipeline thread cuts each source into utterances, assembles them into recordings, and encodes them, then
   publishes each recording to the bus. No locks, no epochs, and no store lookups from inside the pipeline.
4. **The media effects follow one derived message.** `AudioActivityChanged` says what is going on right now
   (receiving, transmitting, a line call, a replay, a tone). Pause Media and Duck Discord subscribe to it, and know
   nothing about recording, playback, alerts or lines.
5. **`RemoteHub` stays the one explicit adapter between the UI and the modules**, written out by hand. It forwards
   bus messages to the UIs instead of following C# events, and loses the state that isn't the protocol's. The protocol
   doesn't change.

## Message conventions

| Kind | Naming | Carries | The bus |
|---|---|---|---|
| **Fact** | Past tense: `IncomingTransmissionStarted`, `RecordingCaptured` | What happened, with what a subscriber needs to act on it | Hands it on, and forgets it |
| **State** | `…Changed`: `LinesChanged`, `SessionChanged` | The whole new value | Hands it on, and forgets it |

Commands are not messages: `RemoteHub` calls the module's method, as it does today.

Facts and states are immutable records. Because each state message carries its value, a subscriber keeps its own copy
of what it needs, instead of holding the publisher to call a getter. That is what removes most of today's constructor
dependencies. A module that publishes state publishes it once when it starts, as well as on each change. Every module
subscribes when it is constructed, before anything starts, so none misses that first value.

`IMessageBus` stays as it is today: publishing never waits, delivery is in order on one loop, a handler that throws is
isolated, and subscriptions are disposable. The only addition is a test double that delivers at once, so that tests
need no waiting.

## Threads

| Thread | Runs | Must not |
|---|---|---|
| Audio threads (AFV's mixer, the microphones, Mumble) | The taps: copy audio into the capture channel. The replay outputs and the receiver silencing, which must stay in the audio path | Run logic, take locks other modules take, publish to the bus |
| **Capture pipeline** (one thread) | Segmenting, assembling, encoding. Owns all capture state, unlocked | Touch vatSys, or modules' state |
| **Bus loop** | Message handlers, one message at a time, in order | Block: anything that waits on vatSys is a `Task` the loop does not wait for |
| vatSys's UI thread | The vatSys adapters, through `VatSysThread`. vatSys's events are turned into bus messages here | Run module logic |
| Web server sockets | Reading and writing WebSockets. `RemoteHub`'s commands, and the module methods they call | |

**Each module protects its own state** (decision 2). A module's message handlers run on the bus loop, and its command
methods on the web server's threads, so a module that has state guards it with its own lock, as the services do today.
No lock is shared between modules, and no module calls another while holding its lock. Publishing never waits, so a
module may publish while holding its lock.

What vatSys does still comes back as a message. For example, `SetReceive` awaits vatSys, and the stations come back as
`RadioStationsChanged`; the command does not update a copy of its own.

## Modules

Solid arrows are messages on the bus. Dashed arrows are direct calls, which only go inwards: the UI's commands into the
modules, and the modules' commands out to vatSys and Windows through interfaces.

```mermaid
flowchart LR
    UI["Web UI<br/>(store.ts)"]

    subgraph Edge["VSCSExtension: the edge"]
        WebServer
        Adapters["vatSys adapters<br/>lines, radio, session, pilot,<br/>audio settings, Request Break,<br/>handoffs, keybinds"]
        Taps["Audio taps + attachments<br/>receivers, mic, lines,<br/>replay outputs, mains noise"]
        WinMedia["Windows media,<br/>Discord volume"]
        WindowManager["WindowManager<br/>VSCS + chat windows, menu"]
    end

    subgraph Core["VSCSExtension.Core"]
        RemoteHub["RemoteHub<br/>the UI protocol"]
        Bus[("Message bus")]
        subgraph Modules["Modules: each a folder, each guards its own state"]
            Session
            Radio["Radio<br/>+ PTT holders"]
            Coordination["Coordination<br/>+ call history"]
            Playback["Playback<br/>recordings, replay"]
            Alerts
            Afk
            AudioSettings["Audio settings<br/>+ meter clients"]
            Activity["Audio activity"]
            Effects["Media effects"]
        end
        Capture["Capture pipeline<br/>its own thread"]
    end

    UI <-- WebSocket --> WebServer
    WebServer --- RemoteHub

    RemoteHub -. "commands,<br/>state_get" .-> Modules
    Modules -- "publish" --> Bus
    Bus -- "deliver" --> Modules
    Bus -- "deliver: forwarded<br/>to the UIs as events" --> RemoteHub

    Adapters -- "publish: vatSys's<br/>events as messages" --> Bus
    Modules -. "ICoordinationProvider,<br/>IRadioProvider, …" .-> Adapters

    Taps -- "audio + markers<br/>(channel, not the bus)" --> Capture
    Bus -- "wipe, lines, stations,<br/>session (in-band)" --> Capture
    Capture -- "RecordingCaptured,<br/>…Started / …Ended" --> Bus

    Effects -. "IMediaControl,<br/>IAppVolume" .-> WinMedia
    Bus -- "deliver" --> WindowManager
```

Each module is a folder in Core: its messages (`Messages.cs`), its state, its methods for `RemoteHub`, and one
`services.AddX()` that registers it. A module may reference another module's **messages**, never its **services**.
Only `RemoteHub` and the composition root know every module.

| Module | Owns | Subscribes to | Publishes |
|---|---|---|---|
| **Session** | | (adapter publishes) | `SessionChanged`, `NetworkDisconnected`, `AfvDisconnected`; and the radar adapter `SelectedPilotChanged` (in `Radar`) |
| **Radio** | Which UIs hold PTT (`PushToTalk`; `RemoteHub` tells it when one disconnects) | | `RadioStationsChanged`, `OwnTransmissionStarted/Ended` (from the adapter) |
| **Coordination** | Providers' routing, the layout, the call history | `ProviderLinesChanged(providerId)` | `LinesChanged(lines, tabs)` (every provider's), `LineDialled`, `CallHistoryChanged`, `LineCallStarted/Ended` |
| **Capture** | The pipeline (below) | `NetworkDisconnected`, `AfvDisconnected`, `LinesChanged`, `RadioStationsChanged`, `SessionChanged`, `CaptureUnavailable` (forwarded in-band) | `RecordingCaptured`, `CaptureWiped`, `IncomingTransmissionStarted/Ended`, `LineSpeechStarted`, `LineAudioStarted/Ended`, `BlockingStarted/Ended` |
| **Playback** | The recordings kept, the replayer, its settings | `RecordingCaptured`, `CaptureWiped`, `CaptureUnavailable`, `AfkChanged`, `OwnTransmissionStarted`, `IncomingTransmissionStarted`, `LineSpeechStarted`, `ReplayKeyPressed`, `ReplayKeybindsChanged` | `RecordingsChanged`, `ReplayStateChanged`, `ReplayStarted/Ended`, `PlaybackSettingsChanged` |
| **Audio activity** | What is going on now | The started/ended facts (`LineCallStarted/Ended` from Coordination) | `AudioActivityChanged` |
| **Media effects** | Pause Media, Duck Discord, their timers, the effects settings | `AudioActivityChanged` | `EffectsSettingsChanged` |
| **Alerts** | Blocked, the tones, their settings | `BlockingStarted/Ended`, `OwnTransmissionEnded`, `HandoffsSeen`, `HandoffRefused`, `AfvDisconnected`, `NetworkDisconnected` | `BlockedChanged`, `AlertToneStarted/Ended`, `AlertSettingsChanged` |
| **AFK** | AFK and its periods | (Request Break, through `IRequestBreak`) | `AfkChanged` |
| **Audio settings** | The input meter's clients (`InputLevelMeter`; `RemoteHub` tells it when one disconnects) | | `AudioDevicesChanged`, `AudioKeysChanged` (from the adapter), `InputLevelMeasured` |
| **Window, remote access** | | | `WindowFullscreenChanged`, `WindowMiniChanged`, `WindowAlwaysOnTopChanged`, `RemoteAccessChanged` |

`RemoteHub` isn't a module: it is the adapter for the UI protocol. It subscribes to the messages the UI shows, and
calls the modules for commands and `state_get`.

## Two flows, end to end

### A transmission is received

From the audio thread to the media effects, Playback, and the UI. The capture pipeline and the bus loop are each one
thread, so each column below runs in order.

```mermaid
sequenceDiagram
    autonumber
    participant AFV as AFV mixer<br/>(audio thread)
    participant Tap as ReceiverTap
    participant Pipe as Capture pipeline<br/>(its thread)
    participant Bus as Bus<br/>(its loop)
    participant Act as Audio activity
    participant Fx as Media effects
    participant PB as Playback
    participant Hub as RemoteHub
    participant UI

    AFV->>Tap: Read(buffer)
    Note over Tap: AFV raises ReceivingCallsignsChanged
    Tap->>Pipe: SpeakersChanged(122.4, ["QFA1"])
    Tap->>Pipe: AudioCaptured(block), every block
    Note over Pipe: MarkedSegmenter starts an utterance<br/>(with its 150 ms pre-roll)
    Pipe->>Bus: IncomingTransmissionStarted(122.4, ["QFA1"])
    Bus->>Act: Receiving on
    Act->>Bus: AudioActivityChanged(Receiving)
    Bus->>Fx: busy
    Note over Fx: pauses media, lowers Discord
    Bus->>PB: IncomingTransmissionStarted
    Note over PB: stops a transmission replaying,<br/>if the settings say so
    PB->>Bus: ReplayStateChanged(state)
    Bus->>Hub: ReplayStateChanged
    Hub->>UI: event playback:state

    Note over AFV,Tap: the pilot stops talking
    Tap->>Pipe: SpeakersChanged(122.4, [])
    Pipe->>Bus: IncomingTransmissionEnded(122.4)
    Bus->>Act: Receiving off
    Act->>Bus: AudioActivityChanged(None)
    Bus->>Fx: quiet
    Note over Fx: starts the resume delay

    Note over Pipe: 350 ms hangover ends: utterance closed<br/>TransmissionAssembler keeps the loudest copy<br/>encoded to Opus
    Pipe->>Bus: RecordingCaptured(recording)
    Bus->>PB: RecordingCaptured
    Note over PB: adds it to the store (under its lock)
    PB->>Bus: RecordingsChanged(recordings)
    Bus->>Hub: RecordingsChanged
    Hub->>UI: event playback:recordings

    Note over Fx: resume delay passes, still quiet:<br/>media plays, Discord's volume returns
```

The capture pipeline never calls a module, and the media effects never ask anyone whether the radio is busy. Each
learns only what it needs from the bus.

### The controller presses a line key

A command goes in by direct calls, and the change comes back as messages.

```mermaid
sequenceDiagram
    autonumber
    participant UI
    participant Hub as RemoteHub<br/>(socket thread)
    participant Co as Coordination
    participant Ad as VatSys coordination<br/>adapter
    participant V as vatSys<br/>(UI thread)
    participant Bus as Bus<br/>(its loop)
    participant Act as Audio activity
    participant Cap as Capture

    UI->>Hub: invoke coordination_call {provider, id}
    Hub->>Co: Call(lineKey)
    Co->>Bus: LineDialled(lineKey)
    Co->>Ad: ICoordinationProvider.Call(id)
    Ad->>V: VatSysThread.Run(line.Call)
    Hub-->>UI: response ok

    V-->>Ad: line.StateChanged
    Ad->>Bus: ProviderLinesChanged("vatsys")
    Bus->>Co: ProviderLinesChanged
    Note over Co: reads every provider's lines,<br/>places the tabs
    Co->>Bus: LineCallStarted (a hotline or coldline connected)
    Co->>Bus: LinesChanged(lines, tabs)
    Bus->>Co: LinesChanged (the call history)
    Co->>Bus: CallHistoryChanged(calls)

    Bus->>Hub: LinesChanged
    Hub->>UI: event coordination:lines
    Hub->>UI: event coordination:tabs
    Bus->>Hub: CallHistoryChanged
    Hub->>UI: event calls:history

    Bus->>Act: LineCallStarted
    Note over Act: LineCall on,<br/>so the media effects pause as well
    Bus->>Cap: LinesChanged
    Note over Cap: forwards the lines into the pipeline,<br/>where the LineCallAssembler starts a call
```

When the UI first connects, it still sends `state_get`. `RemoteHub` builds the `StateSnapshot` by calling each
module's getter (`coordination.GetLines()`, `playback.GetRecordings()`, …), and the reply carries the whole state,
however many recordings and lines there are, as it does today.

## The audio pipeline

This is the biggest change, and the part that removes the most moving parts.

### Your idea, refined

Treating each input as its own stream is right. The refinement is **where** mixing happens. I would not mix live
streams into a recorder, for four reasons:

- The sources run on different clocks and block sizes. AFV's receivers are pulled by AFV's mixer, while the
  microphones and Mumble push. Mixing them live needs jitter buffers and alignment.
- A line streams continuously, noise included, so a live mix would record the noise too.
- Transmissions on different frequencies, and the same transmission heard on several transceivers, must stay
  apart: the first become separate recordings, and the second must be deduplicated, not mixed.
- Only line calls are ever mixed (both sides of one call), and only once their speech is known.

So each stream is first **cut into utterances** (talk spurts), and utterances are then **assembled** into
recordings. Mixing becomes a pure function over finished utterances, as it is today in `CoordConversation`, but
without its threads and locks.

```mermaid
flowchart LR
    subgraph AT["audio threads (copy only)"]
        RT["ReceiverTap ×N<br/>audio + speakers marker"]
        MT["MicTap<br/>audio + 'sending on frequency'"]
        LMT["LineMicTap<br/>audio + 'sending to a line'"]
        LT["LineTap<br/>audio per remote user"]
    end

    CH[["Channel&lt;CaptureEvent&gt;<br/>(audio, markers, control)"]]

    subgraph PT["capture pipeline thread"]
        MS["MarkedSegmenter<br/>(per receiver)"]
        GS["GatedSegmenter<br/>(own voice)"]
        VS["VoiceSegmenter<br/>(per remote user)"]
        TA["TransmissionAssembler<br/>dedupe receivers, own TX's frequencies"]
        LA["LineCallAssembler<br/>join a call, bleed check, mix"]
        EN["Encoder (Opus)"]
    end

    RT & MT & LMT & LT --> CH
    CH --> MS & GS & VS
    MS --> TA
    GS -- frequency --> TA
    GS -- line --> LA
    VS --> LA
    TA -- "recent transmissions<br/>(for the bleed check)" --> LA
    TA & LA --> EN
    EN --> BUS[("bus: RecordingCaptured(recording)")]
    MS & VS -. "facts: …Started/Ended,<br/>Blocking…" .-> BUS
```

### The parts

**`ICaptureWriter`** is all a tap sees of capture. Writing copies the samples into a pooled buffer, stamps the time,
and puts a `CaptureEvent` on one `Channel<CaptureEvent>`, so no capture logic runs on an audio thread:

```csharp
public interface ICaptureWriter
{
    void Audio(SourceId source, short[] samples, int count);   // mono 48 kHz, copied
    void Speakers(SourceId source, uint frequencyHz, IReadOnlyList<string> callsigns, bool whileTransmitting);
    void Gate(SourceId source, bool open);                     // own voice: sending on frequency
    void Gone(SourceId source);                                // drop what it was saying
    void Context(CaptureContext context);                      // callsign, position, transmit frequencies, lines
}
```

The events inside the pipeline (`AudioCaptured`, `SpeakersChanged`, `GateChanged`, `SourceGone`, `ContextChanged`,
`WipeRequested`, `Ticked`) are internal to Capture.

`SourceId` names the kind of source and its instance: `Receiver(key)` (one per tap), `OwnFrequency`, `OwnLine`, and
`RemoteLine(user)`. The kind also says the units: receivers and own frequency audio are in stored (headroom-scaled)
units, as they are kept. Line audio is in real units, because the voice detector's thresholds are real levels; the
`VoiceSegmenter` scales an utterance to stored units when it closes it.

**Taps** (in `VSCSExtension`, the only audio code that knows vatSys):

- Each tap converts its source's format (`CaptureFormat`: AFV's float mix, or 16-bit PCM) and writes it.
- The receiver tap also keeps the silencing it does today, because that must happen in the audio path. It reports
  `WhileTransmitting` on its speaker markers (and again without it when the controller stops transmitting), and
  capture publishes `BlockingStarted/Ended` from that.
- The microphone tap gives its audio to `OwnVoiceInput` (Core). That follows push to talk (`IMicrophone`), writes the
  gate, and applies the gain AFV sends at.
- Taps hold no recorder, and do not know the bus.

**Attachments** replace the five hand-written "has vatSys replaced the object I hooked?" checks:

```csharp
// Finds vatSys's current object; when it is a different one, detaches from the old and attaches to the new
// What attach returns detaches when disposed, and is ticked while attached if it is ITickable (the receiver taps)
sealed class Attachment<T>(string name, Func<T?> find, Func<T, IDisposable> attach, ILogger logger) where T : class;
```

The AFV soundcard (receiver taps, frequency replay), the AFV mic mix (mic tap, mains noise), Mumble's protocol (line
tap), Mumble's mixer (line replay) and Mumble's mic mix (line mic tap) each become one declaration, ticked by one
timer, in `AudioAttachments`.

**`CaptureProcessor`** is the pipeline's logic, single-threaded. `CapturePipeline` runs it on its thread; tests call it
directly, as an `ICaptureWriter` that handles each call at once.

**Segmenters** (Core) take events and give back utterances, and have no threads, no locks, no clock other than the
events' times, and no vatSys. They publish the start/end facts of what they see:

| Segmenter | For | Cuts by | Was |
|---|---|---|---|
| `MarkedSegmenter` | Each AFV receiver | AFV's speaker markers: 150 ms pre-roll, 350 ms hangover, 250 ms minimum, 90 s split | `ClipRecorder` |
| `GatedSegmenter` | Own voice on frequency | The gate, and a 400 ms stream timeout. Stamped with the frequencies, callsign and position from `CaptureContext` when its audio starts | `OwnTxRecorder` |
| `VoiceSegmenter` | Each voice on a line, the controller's own included | Level against its noise floor (the existing VAD). vatSys's line mic has no gate: it sends an open mic | `CoordRecorder.Stream` |

**Assemblers** (Core) are also single-threaded:

- **`TransmissionAssembler`** receives every receiver's and the own voice's transmissions.
  - It drops silence, but never the controller's own, which it keeps at once.
  - It holds a received transmission until no receiver on its frequency is still receiving (at most 2 s), then keeps
    the loudest of the copies of it (same frequency, overlapping, a callsign in common). Copies are never encoded, and
    a copy that arrives after one was kept is dropped.
  - It keeps an index of the transmissions kept in the last 10 minutes (times, callsigns, speech level) for the bleed
    check.
- **`LineCallAssembler`** is today's `CoordConversation`. A call starts and ends by the lines in `CaptureContext`,
  and by line audio still arriving. The bleed check (`CallBleed`) runs against the transmission index, not the
  store. It mixes both sides, and logs silent calls.

**Encoding**: the processor Opus-encodes each recording kept and publishes `RecordingCaptured(CapturedRecording)`:
the times, who, the flags, the Opus frames and the speech level. Capture assigns no ids: Playback makes the `Clip`.

**Context**: `CaptureContext` (callsign, position ID, transmit frequencies, the hotlines and coldlines with a call on
them) goes into the channel in-band. `CaptureContextFeed` follows `SessionChanged`, `RadioStationsChanged` and
`LinesChanged`, and writes it whenever any changes.

**Wiping**, for privacy, becomes ordered instead of counted. When `CapturePipeline` sees `AfvDisconnected` (wipe the
transmissions) or `NetworkDisconnected` (wipe everything), it writes a wipe into the channel. The pipeline drops
everything in progress of that kind and publishes `CaptureWiped(kind)`. Playback wipes its store when it receives
`CaptureWiped`. Because the pipeline publishes in order, every `RecordingCaptured` from before the wipe arrives before
`CaptureWiped`, and none from after. `ClipFinalizer`'s discard counters, its own thread and its locks all go.

**Time without audio:** a timer writes a tick into the channel every 100 ms, so streams that stop still close.
Tests tick the processor themselves.

### What gets simpler

| Today | Proposed |
|---|---|
| Recording logic on four kinds of thread (AFV audio, mic capture, Mumble network, timers), plus the finalizer's thread | Copying on the audio threads, and everything else on one pipeline thread |
| Locks in `CoordRecorder`, `OwnTxRecorder`, `CoordConversation`, `ClipFinalizer`, `ClipStore`, `AudioHook` | None in the pipeline. `ClipStore`'s lock stays only where the replayer reads on an audio thread |
| `ReceiverTap` holds a `ClipRecorder` and the bus | The tap copies, silences and marks |
| `OwnTxRecorder` reads `IRadioProvider` and `ISessionProvider` | The segmenter reads the in-band `CaptureContext` |
| `CoordConversation` reads `ClipStore`, and is ticked by `PlaybackService` with lines from `CoordinationService` | Lines arrive in-band, and the bleed check uses the assembler's index |
| `PlaybackService` exposes `Finalizer`, `Replayer`, `CoordRecorder`, `OwnTx` and `Enable*` for the hooks | Playback exposes nothing to the taps. The replay outputs are the only objects the edge attaches |
| Discard counters to drop a recording encoded during a wipe | An in-band `Wipe`, and `CaptureWiped` after it |
| Testing a recorder needs fakes of the bus, the sink and the providers | Push audio, read utterances, on a fake clock |

## Audio activity, and the media effects

`AudioActivityTracker` (in `Core/Activity`) folds facts into one state:

```csharp
[Flags] enum AudioActivity { None = 0, Receiving = 1, Transmitting = 2, LineCall = 4, LineAudio = 8, Replay = 16, Tone = 32 }
sealed record AudioActivityChanged(AudioActivity Activity);
```

| Flag | On at | Off at | Published by |
|---|---|---|---|
| `Receiving` | `IncomingTransmissionStarted` (per frequency) | `IncomingTransmissionEnded` on the last one | `ClipRecorder` (the capture pipeline later) |
| `Transmitting` | `OwnTransmissionStarted` | `OwnTransmissionEnded` | The vatSys radio adapter |
| `LineCall` | `LineCallStarted`: a hotline or coldline connected | `LineCallEnded`: none connected | `CoordinationService` |
| `LineAudio` | `LineAudioStarted`: line audio arriving | `LineAudioEnded`: none for a moment | `CoordRecorder` (the capture pipeline later) |
| `Replay` | `ReplayStarted` | `ReplayEnded` (stopped, ended or paused) | `PlaybackService` |
| `Tone` | `AlertToneStarted` | `AlertToneEnded`, once the last tone queued ends | `AlertPlayer` |

`IncomingTransmissionStarted` / `IncomingTransmissionEnded` are the names for "a transmission is being received". They
keep the project's terms (a transmission is radio, a call is a line). For now they end after the recording's hangover,
as the busy check did; once the capture pipeline has AFV's speaker markers, they can end at once.

**Media effects** subscribes to `AudioActivityChanged`. Busy means anything but `None`. Pause Media and Duck Discord
react at once, and keep their 100 ms tick for the resume delay and Discord's checks, but no longer poll five sources.
They no longer depend on Playback, Alerts, Coordination or Radio. The quack plays by publishing
`PlayAlertTone(Quack)`, which Alerts handles.

The mains background noise is an effect on the transmitted audio, not recording, so it is its own attachment to the
AFV mic mix, attached while the effects' settings have it on. It reads the setting from `IEffectsState` each tick:
`EffectsSettingsChanged` would still need the first value read, and the tick runs anyway.

## The UI protocol: `RemoteHub`

`RemoteHub` stays the one place that maps the protocol to the modules, written out by hand: `state_get` and
`StateSnapshot`, the command switch, and the event names. It may know every module, as the composition root does.
One readable file listing the whole protocol is worth that coupling. The protocol does not change (decision 1).

What changes:

- **It forwards bus messages instead of following C# events.** The messages carry their values, so each handler is
  one line, with no getter to call back:

  ```csharp
  bus.Subscribe<LinesChanged>(m => Emit(Events.Lines, m.Lines));
  bus.Subscribe<RecordingsChanged>(m => Emit(Events.PlaybackRecordings, m.Recordings));
  ```

- **The state that isn't the protocol's moves out.** The call history moves to Coordination, the PTT holders to
  Radio, and the meter's clients to Audio settings. When a UI disconnects, `RemoteHub` tells Radio and Audio settings,
  as it does today.

  Done in step 7, with these differences from the plan:
  - `ProviderLinesChanged` carries only the provider's ID. Coordination reads the lines from the provider, as
    `state_get` does, so there is one source for them.
  - The lines and their tabs are one message, `LinesChanged(lines, tabs)`: the tabs are worked out from the lines,
    and the UI wants both at once.
  - The window's three changes are three messages, one per UI event.
  - There is no `AudioVolumesChanged`: vatSys doesn't say when its volumes change. As today, a command that changes
    an audio setting tells every UI itself (`EmitAndReturn`). (Remote access did too, until step 8.)
  - `IAudioSettings.InputLevel` stays a C# event. It is the microphone's level, many times a second, and the meter
    follows it only while a UI shows the meter. What the meter publishes (`InputLevelMeasured`) goes on the bus.
  - `FrequencyFormat` moved to Core's shared root, so Alerts no longer needs Radio.
  - The call history now follows every `LinesChanged` from the start, so a line already connected when the
    extension starts counts as a call. (Before, the history began with the lines as they were when the first UI
    connected.)
  - The subscribers are created before the adapters start, so they hear the adapters' first publications: the bus
    drops a message that nothing subscribes to.
- **Commands call the module directly**, as today, against the modules' smaller interfaces.
- **Optionally, split it by feature** into partial classes (`RemoteHub.Playback.cs`, …), purely so it is easier to
  read.
- **Later, if wanted:** generate the TypeScript types from the C# records at build time, so names and shapes can't
  drift. It is a build tool, not something that runs in the extension.

## The edge (`VSCSExtension`)

- **`Extension`** keeps only composition and start/stop (`services.AddCoordination().AddRadio().AddCapture()…`).
  Each module that needs starting implements one `IStartable`, started in the order registered and stopped in
  reverse.
- **`WindowManager`** takes the menu items, the VSCS and chat windows, and the built-in VSCS's toggling out of
  `Extension`.
- **vatSys adapters** turn vatSys events into bus messages on vatSys's UI thread, and implement the command
  interfaces (`ICoordinationProvider.Call`…). The providers' C# events go: a coordination provider publishes
  `ProviderLinesChanged` instead.
- **`VatSysHooks` goes.** In its place (done in steps 5 and 6):
  - `AudioAttachments` ticks the attachments, and `WindowsMediaEffects` gives the effects Windows's media and Discord.
  - The session adapter publishes `AfvDisconnected` and `NetworkDisconnected`. Alerts forgets Blocked on them itself.
  - A `SayAgainPluginGuard` publishes `CaptureUnavailable(reason)`.
  - `HandoffMonitor` publishes what vatSys shows (`HandoffsSeen`, four times a second, and `HandoffRefused`). Alerts
    runs the handoff rules (`HandoffTracker`) and decides on the tones: a handoff waiting repeats by Alerts' settings,
    so the monitor can't decide when one has "occurred".
  - The keybind poller publishes `ReplayKeyPressed(Transmission | LineCall)`, and Playback applies the SAY AGAIN
    rule. The UI's keys still send the one-thing commands, as the UI chooses today.
  - The Keyboard window's injector publishes `ReplayKeybindsChanged`. It keeps its own copy of the bindings, as it
    reads a binding back as soon as it sets it, before Playback has heard.
- **`FrequencyChatWindow`** gets its frequencies and session from state messages, and sends through an
  `IFrequencyText` adapter, so its logic (addressing, enabling) can move to Core and be tested.
- **The `RemoteAccess` ↔ `WebServer` cycle goes:** `WebServer` follows `RemoteAccessChanged`.

Done in step 8, like so:
- Each module has an `AddX()` in its folder (`AddCoordination`, `AddRadio`, `AddCapture`, `AddPlayback`,
  `AddAlerts`, `AddAfk`, `AddAudioActivity`, `AddAudio`, `AddRemoteHub`), which registers its services with
  `AddModule<T>()`. `StartModules()` creates every module in the order registered, then starts those that are
  `IStartable`. Creating them all first is what made `Extension`'s list of subscribers to resolve early unnecessary:
  the bus drops a message that nothing subscribes to. The adapters register with `AddModule` too, after the modules.
  The container disposes them in reverse, which is how they stop, as before.
- `VatSysAudio` (a startable) does what `Extension.StartAudio` did: the Say Again guard, the attachments, the media
  effects, the handoff monitor and the replay keybinds.
- `WindowManager` is the windows and the menu items, started with the web server's URL after the web server starts.
- `FrequencyChat` (Radio) keeps the title, whether the controller may send, and the addressee, and publishes
  `FrequencyChatChanged`. The window tells it which aircraft is selected, and shows the messages, which vatSys keeps.
  `VatSysFrequencyText` sends as vatSys's VSCS did. `FrequencyFormat` now formats in the invariant culture, so the
  title reads "118.500" on a machine whose decimal separator is a comma, as the UI does.
- `WebListeners` is the listening (local, and on the network), and has no dependencies. `RemoteAccess` uses it to
  listen on the network, and publishes `RemoteAccessChanged`. `WebServer` uses it to accept, and disconnects the other
  devices when remote access changes. `RemoteHub` forwards `RemoteAccessChanged` to every UI.

## Rules (enforced by tests)

1. `VSCSExtension.Core` never references vatSys, CefSharp or WinForms. *(Already enforced by the references.)*
2. A Core module may depend on `Core` itself (the settings, `FrequencyFormat`), `Core.Messaging`, `Core.Pcm`, its own
   namespace, and other modules' `Messages` only.
3. Only `VSCSExtension.VatSys` references vatSys's types. Only `VSCSExtension.VatSys.Attachments` references AFV and
   Mumble internals, through `VatSysBridge` (which holds all the reflection into vatSys).
4. Taps reference nothing in Core but the capture contracts (`ICaptureWriter`, `SourceId`, `CaptureFormat`,
   `OwnVoiceInput`).
5. Messages are immutable records. State messages carry the whole value.
6. Only `RemoteHub` and the composition root may depend on every module.

Every rule is an architecture test (`ArchitectureTests`), which reads the assemblies with **Mono.Cecil** (rule 6 as
rule 2's exception). Rules 3 and 4 read the extension's assembly as last built, by the IDE or by the build script
(which compiles before it tests): the tests can't build it, as that needs vatSys. So does the convention against
`volatile`. A rule the code breaks lists where, and the list only shrinks. Rule 3's lists the windows, which are
vatSys forms, and `Extension` and `ExtensionSettings`, which use vatSys's Files folder.
Messages live in each module's `Messages` namespace.

## Libraries

| Library | Use | Recommendation |
|---|---|---|
| **Mono.Cecil** | The rules above, as tests. (NetArchTest can't express "another module's `Messages` only", and misses compiler-made types) | Add (tests only) |
| **System.Buffers** `ArrayPool<T>` | The taps' buffers, so the audio threads allocate nothing | Use (in the BCL, and in System.Memory for net472) |
| **System.Threading.Channels** | The capture channel, and the bus | Keep |
| **A C# → TypeScript generator** (TypeGen, or Tapper) | The UI's message types | Optional, later, as a build step |
| **Microsoft.Extensions.TimeProvider.Testing** | Already in the tests | Keep. It drives the pipeline's and effects' timers |
| **System.Reactive (Rx.NET)** | Derived streams (`DistinctUntilChanged`, `Throttle`) | Not now. The derivations needed (activity, resume delay, distinct) are a few lines each. Worth it only if many more appear |
| **MediatR** | Commands | Don't extend it. The project pins 12.5, the last version under the Apache licence, and later versions are commercially licensed (with a free tier for small users). `RemoteHub` calling the modules needs no library. Keep MediatR only at the plugin-messaging edge |
| **WebRtcVadSharp** | Replacing the line VAD | No. It is a native DLL that ILRepack can't merge, and the existing VAD is tuned to vatSys's lines (raw mic noise, 1.4% loopback) |
| **Akka.NET, Stateless** | Actors, state machines | No: the pipeline thread owns the capture state, and each module guards its own |

## The order of the refactor

Each step builds and ships on its own, and the behaviour stays the same.

1. **The bus:** add the immediate test bus, move the messages into `Messages` namespaces, and add the architecture
   tests with today's violations listed.
2. **Audio activity and the media effects** (your first concern, and the smallest proof of the pattern). Publish
   the started/ended facts from where they happen today, add `AudioActivity`, move the effects onto it, and delete
   the effects' four dependencies and the polled getters behind them.
3. **Characterisation tests** for `ClipRecorder`, `OwnTxRecorder`, `CoordRecorder`, `CoordConversation` and the
   finalizer's dedupe, run on synthetic audio. They pin today's behaviour before the port.
4. **The capture pipeline.** Add the channel, the pipeline thread and the encoder, the segmenters and assemblers for
   own voice, the receivers and the lines, and the in-band wipe. Point the taps at `ICaptureWriter`, and make
   Playback keep what `RecordingCaptured` brings. Delete the old recorders, `CoordConversation` and `ClipFinalizer`.
   (Done in one step: the recorders shared the finalizer and the store, so none could move alone.)
5. **Attachments:** rewrite the hooks as attachments and taps, split up `VatSysHooks`, and move the mains noise to the
   edge.
6. **Playback** becomes a module (store, replayer, handlers). The keybinds and handoffs move to messages, and
   `PlaybackService`'s exposed internals go.
7. **Providers publish state, and `RemoteHub` forwards bus messages.** Its C# event subscriptions go, and the call
   history, PTT holders and meter clients move to their modules.
8. **The edge:** `Extension` → composition and `WindowManager`. Remove the `RemoteAccess` cycle, and move the chat
   window's logic to Core.
9. **The UI, optionally:** generated types, and the store split by feature.

   Done in step 9, without the generated types. Each feature's state is in `ui/src/lib/features/`: its slice of
   the state, what it is while not linked, and how it follows the extension's events (by name). `store.ts` puts them
   together, so the 30-case switch is gone, and keeps the commands, as a feature file that imported the store would
   make a cycle. Generating the TypeScript types needs a tool (TypeGen, or Tapper) in the build, which is a decision
   of its own; `types.ts` is still written by hand.

## Decisions

| # | Decision |
|---|----------|
| 1 | **The UI protocol doesn't change.** `state_get` and `StateSnapshot` stay, and `RemoteHub` stays the hand-written adapter. There is no generic UI gateway, command router or state kept on the bus. |
| 2 | **Each module protects its own state** with its own lock. There is no single loop that owns every module's state. |
| 3 | **Line calls are mixed into one recording when they are captured**, as now. |
| 4 | **Encoding runs on the capture pipeline's thread.** Recordings may be late, but nothing is lost. If it proves too slow, encoding moves to a second stage. |
| 5 | **Modules are folders in Core**, with architecture tests, not one assembly each. |
