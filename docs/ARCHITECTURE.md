# VSCS Extension: Architecture

A vatSys extension that replaces vatSys's VSCS window with a web UI modelled on the
[vacs](https://github.com/vacs-project/vacs) client. It drives vatSys's own VSCS: its frequencies, and its hotlines,
coldlines, and monitor lines. It needs no server, and it sends nothing to the VATSIM network itself.

## Decisions

| # | Decision |
|---|----------|
| 1 | The UI is a web app served by an HTTP server inside the extension. |
| 2 | The UI looks and works like the vacs client. |
| 3 | React, Vite, TypeScript, and Tailwind CSS 3. The Fallout build builds the UI (the `BuildFrontend` target, which `Compile` depends on) and embeds it into the extension and plugin assemblies. Other builds (for example, from an IDE) have no UI, and serve a page that says so. |
| 4 | The UI is shown in a vatSys window, in the CefSharp browser that vatSys ships. It can also be opened from any browser. |
| 5 | vatSys's VSCS window is hidden while ours is open, and comes back when ours closes. |
| 6 | Coordination uses vatSys's own lines, through vatSys's public plugin API. vatSys sets up the calls and carries the audio. |
| 7 | Coordination is behind `ICoordinationProvider`, so another calling system (for example, our own WebRTC calls) can be added or swapped in later. |
| 8 | Extensions may not send PDUs over the VATSIM network, so no signaling over FSD. |
| 9 | Frequency and line recording, and Say Again, come from [Say-Again](https://github.com/Verbjimtim/Say-Again) (MIT, © Verbjimtim), on the PLAY BACK and SAY AGAIN keys, with its AFK, alerts and media effects. They are features of the extension, not a module of their own. See [Recording, replay and alerts](#recording-replay-and-alerts). |

We considered integrating with vacs itself (its network and WebRTC calls). We did not, because vacs has one kind of
call, which rings until it is answered, like a coldline. It has no hotlines.

## Components

```
┌──────────────────────────── vatSys process ─────────────────────────────┐
│                                                                         │
│  VSCSExtension (net472, ILRepacked)                                     │
│  ├─ Extension.cs          wiring, Windows menu toggles, the windows     │
│  ├─ VatSys/                                                             │
│  │   ├─ VatSysCoordinationProvider   Audio.VSCSLines, Call/Answer/HangUp│
│  │   ├─ VatSysAtisProvider           ATISes on the air, ATIS monitor    │
│  │   ├─ VatSysRadioProvider          Audio.VSCSFrequencies, Rx/Tx, PTT  │
│  │   ├─ VatSysSessionProvider        Network.IsConnected, Callsign      │
│  │   ├─ VatSysSelectedPilotProvider  the track selected on the radar    │
│  │   ├─ VatSysRequestBreak           Request Break, for AFK             │
│  │   ├─ VatSysAudioSettings          volumes, audio devices             │
│  │   ├─ BuiltInVscsWindow            shows/hides MMI.VSCSWindow         │
│  │   ├─ VatSysThread                 runs code on vatSys's UI thread    │
│  │   ├─ Hooks/   VatSysHooks: AFV receivers, lines, mic, media, alerts  │
│  │   │           VatSysBridge: vatSys/AFV/Mumble internals, reflection  │
│  │   └─ Input/   the Replay keybinds, read with DirectInput             │
│  ├─ Media/              Windows media sessions, Discord's volume        │
│  ├─ Hosting/                                                            │
│  │   ├─ WebServer       sockets: embedded UI + WebSocket at /ws         │
│  │   └─ EmbeddedUi      the ui/* resources                              │
│  └─ Windows/                                                            │
│      ├─ VscsBrowserWindow    vatSys BaseForm + ChromiumWebBrowser       │
│      └─ FrequencyChatWindow  frequency text chat, as vatSys's VSCS had  │
│                                                                         │
│  VSCSExtension.Core (net472 + net10.0, no vatSys references, tested)    │
│  ├─ Coordination/   ICoordinationProvider, CoordinationService          │
│  ├─ Atis/           AtisMonitorService (an ATIS key provider), IAtis... │
│  ├─ Radio/          IRadioProvider, RadioStation                        │
│  ├─ Session/        ISessionProvider                                    │
│  ├─ Radar/          ISelectedPilotProvider                              │
│  ├─ Audio/          IAudioSettings, AudioEffects (pause media, duck)    │
│  ├─ Playback/       PlaybackService: recording, replay (SAY AGAIN)      │
│  ├─ Afk/            AfkService, IRequestBreak                           │
│  ├─ Alerts/         AlertService: Blocked, handoff tones                │
│  ├─ Messaging/      IMessageBus: what happened, between the services    │
│  └─ Remote/         RemoteHub: the UI protocol, without the transport   │
└─────────────────────────────────────────────────────────────────────────┘
        ▲ http://localhost:9610/  (ws://localhost:9610/ws)
        │
  source/ui (React + Vite + TS), in the vatSys window or any browser
```

## Coordination providers

`CoordinationService` puts the lines of every registered `ICoordinationProvider` together, and sends each command to
the provider that owns the line. A line is addressed by its `LineKey`: the provider's ID and the provider's own ID for
the line. The UI only talks to the service, so it does not change when a provider is added.

To add a calling system:

1. Implement `ICoordinationProvider` with a new, stable `Id`. Report its lines with `LineType` (hotline, coldline,
   monitor in or out), `LineState` (idle, incoming, outgoing, connected) and `Facility` (en route, terminal,
   aerodrome, ATIS, or unknown; `Facilities.FromCallsign` reads it from a callsign's suffix), and raise
   `LinesChanged` when they change.
2. Register it in `Extension.ConfigureExtension` as another `ICoordinationProvider`.

To replace vatSys's lines, remove the registration of `VatSysCoordinationProvider`.

The ATIS keys are a second provider, `AtisMonitorService` (ID `atis`): see [ATIS monitor](#atis-monitor).

## UI protocol

One WebSocket at `/ws`, modelled on the vacs client's remote-control protocol. The JSON uses camelCase, and enums are
camelCase strings.

| Direction | Message |
|---|---|
| UI → extension | `{"type":"invoke","id":"1","cmd":"<command>","args":{...}}` and `{"type":"ping"}` |
| Extension → UI | `{"type":"response","id":"1","ok":true,"data":...}`, `{"type":"response","id":"1","ok":false,"error":"..."}`, `{"type":"pong"}` |
| Extension → UI | `{"type":"event","name":"<event>","payload":...}` whenever something changes |

| Command | Args |
|---|---|
| `state_get` | none. Returns the session, the pilot selected on the radar (`selectedPilot`, or null), lines, direct access tabs (`tabs`), stations, whether transmitting, the function row's audio keys (`audioKeys`: `{muteInput, speakerTones}`), the call history (`calls`), the line keys' colours from the vatSys profile (`lineColours`, null before the profile loads), recording and replay (`playback`: `{state, calls, settings}`), AFK (`afk`: `{on, periods}`, the recent times away as `{startUtc, endUtc}`), the alerts (`alerts`: `{blocked, settings}`) and the media effects' settings (`effects`). |
| `coordination_call`, `coordination_answer`, `coordination_hangup` | `{provider, id}` |
| `coordination_hangup_all` | none (the END key) |
| `radio_set_rx`, `radio_set_tx` | `{id, value}`. TX on turns RX on; RX off turns TX off |
| `radio_station_options` | none. Returns the stations to offer when adding a frequency: `[{callsign, positionId, frequency, source}]`. First the controller's own position's stations (`ownPosition`), then the profile's other sectors from Sectors.xml with their frequencies, by position ID (`profile`); those already on the VSCS are left out. The vatSys provider reads the own stations' frequencies through vatSys's own AFV client (`GetStation`), by reflection, as vatSys's add page looks stations up |
| `radio_add` | `{name, group}`. Adds (the UI always sends `group: false`; with it, vatSys also adds the station's AFV VCCS stations, which are usually none) a station's frequencies (`Audio.LoadFrequency`, as vatSys's own add page); they arrive as a `radio:stations` event. Needs a VATSIM connection |
| `radio_remove` | `{id}`. Removes a frequency (`Audio.RemoveFrequency`, as vatSys's own remove page) |
| `radio_ptt` | `{value}`. Presses or releases push to talk for this UI. The extension transmits while any UI holds it, and a UI that disconnects lets go. vatSys has no public API for this, so it sets the private `Audio.Transmitting`, as vatSys's own PTT keys do; it never releases a transmission from the PTT key |
| `window_zoom` | `{change}`: `increase`, `decrease` or `reset`. Zooms the vatSys window; returns the new zoom |
| `window_get_zoom` | none. Returns the vatSys window's zoom (the settings page shows it) |
| `window_set_fullscreen` | `{value}`. Returns whether the vatSys window is full screen |
| `window_get_fullscreen` | none |
| `window_set_always_on_top` | `{value}`. Keeps the vatSys window above other windows, or not (kept in `AlwaysOnTop`). Returns whether it is |
| `window_get_always_on_top` | none. Returns whether the vatSys window is kept on top |
| `window_set_mini` | `{value}`. Mini mode: shrinks the vatSys window, where it is, to one direct access key and a key to maximise it (the UI shows `MiniPage`), or gives it back the size and place it had. Leaves full screen; full screen leaves it. Returns whether it is in mini mode |
| `window_get_mini` | none. Returns whether the vatSys window is in mini mode |
| `remote_access_get` | none. Returns `{enabled, urls}`: whether other devices can open the UI, and its addresses with the access key |
| `remote_access_enable` | none. Makes a new access key, listens on the network, and returns `{enabled, urls}` |
| `remote_access_disable` | none. Stops listening on the network (this computer only), deletes the access key, and disconnects other devices' UIs. Returns `{enabled, urls}` |
| `audio_get_volumes` | none. Returns `{radio, microphone, coordination, tones, alerts}`, each a slider position from 0 to 1 |
| `audio_set_volume` | `{kind, value}`: kind one of the volumes above, value 0 to 1. Returns the volumes |
| `audio_get_devices` | none. Returns `{inputs, outputs, input, output, speaker, realisticHf, locked}`: the devices (`{id, name}`), the IDs of those chosen (the speaker null if none), realistic HF, and whether connected to the voice server (the speaker cannot be added or removed, nor realistic HF changed) |
| `audio_set_device` | `{kind: "input" \| "output" \| "speaker", id}`. Chooses a device; for the speaker, `""` is none. Returns the devices |
| `audio_set_realistic_hf` | `{value}`. Turns realistic HF on or off. Returns the devices |
| `audio_set_mute_input` | `{value}`. Mutes the microphone or unmutes it: vatSys's `Audio.MuteInput`, the Mute Input key of its VSCS setup page. Returns the audio keys |
| `audio_set_speaker_tones` | `{value}`. Plays the VSCS's tones on the speaker too, or not: vatSys's `Audio.VSCSTonesToSpeaker`, the Speaker Tones key of its VSCS setup page. Returns the audio keys |
| `audio_meter_start` | none. Sends this UI (only) `audio:input_level` events until `audio_meter_stop` or it disconnects. The extension follows AFV's `InputVolumeStream` only while a UI meters, and sends each the loudest `PeakVU` (0 to 1) of every 50 ms with one, and 0 only after 500 ms with none (`InputLevelMeter`, Core). The UI's meter rises at once and falls at most 1.5 of the scale a second |
| `audio_meter_stop` | none. Stops this UI's meter |
| `calls_clear` | none. Forgets the call history. The history (`CallHistory`, Core) is worked out from the lines' states as they change: ringing in is an incoming call, ringing out an outgoing one, and either is answered once it connects. A line that connects at once is outgoing if a UI called it in the last 10 seconds. It keeps the last 100 calls while the extension runs |
| `audio_set_effects` | `{settings}`. Applies and saves the media effects (pause media, duck Discord), and returns them as applied (in range) |
| `playback_play` | `{id, continuous}`. Plays the recording from the start, instead of any recording playing. Played continuously, it carries on into the newer recordings. Fails if the recording is no longer kept |
| `playback_play_latest` | none. Plays the newest transmission received, if there is one |
| `playback_pause`, `playback_resume` | none. Holds the recording playing where it is, or carries on with it |
| `playback_stop` | none. Stops the replay, and continuous play |

The playback commands each do one thing, and the UI chooses which from `playback:state`'s `playing`. The SAY AGAIN key
pauses or resumes the recording playing, or else plays the latest. PLAY BACK's play keys pause or resume the chosen record if it
is the one playing, or else play it. The END key stops a replay. The Replay Last and Replay Coord keybinds, read by the
extension itself, act as the SAY AGAIN key does.
| `playback_delete_all` | none. PLAY BACK's DELETE ALL: stops any replay and deletes every recording kept |
| `playback_set_settings` | `{settings}`. Applies and saves the replay and recording settings, and returns them as applied (in range). The keybinds in it are ignored: they are set in vatSys's Keyboard window |
| `afk_set` | `{value}`. The AFK key: turns AFK, and vatSys's Request Break, on or off |
| `alerts_set_settings` | `{settings}`. Applies and saves the Blocked and handoff alerts' settings (`blockedTone`: `off`, `during` or `after`), and returns them as applied |

Events: `session`, `radar:selected_pilot`, `coordination:lines`, `coordination:tabs` (after each `coordination:lines`), `radio:stations`, `radio:transmitting`, `window:fullscreen`, `window:always_on_top`, `window:mini`, `calls:history`, `audio:volumes` and `audio:devices` (after any UI changes them, and the devices after vatSys's `Audio.DevicesChanged`), `audio:keys` (after any UI presses one, and after vatSys's `Audio.MuteInputChanged`; vatSys raises no event for Speaker Tones), `remote_access` (after it is turned on or off), `playback:state` (sent only when it changes, checked about every 200 ms), `playback:recordings` (the recordings kept, newest first), `playback:settings`, `afk`, `alerts:blocked` (who blocked the controller, and the frequencies on which they are being blocked; sent only when it changes), `alerts:settings` and `audio:effects`. Each carries the whole new value, so every UI's settings follow the others. `audio:input_level` (a number, 0 to 1) goes only to the UIs metering.

The `window_*` commands and event are for the UI in the vatSys window, which opens the page with `?desktop`. A UI in a browser zooms itself and uses the browser's full screen.

The server only accepts WebSockets from its own pages (the Origin check), so that another website open in a browser on
the same computer cannot control the VSCS. A WebSocket from another device must also carry the access key (`?key=`),
which the QR code's address gives it; the UI keeps the key in local storage.

The Remote Control settings tab (on this computer only) turns on access from the network: the server then listens on every
network, not only on this computer. The server is a small HTTP and WebSocket server on plain sockets (with Microsoft's
`System.Net.WebSockets.WebSocketProtocol` for the WebSocket), not HttpListener. HttpListener hands the listening to
Windows' HTTP service, which needs an administrator to reserve the URL, and whose connections the firewall attributes
to the System process. Our sockets belong to `vatsys.exe`, so the firewall rule vatSys already has lets devices in,
and nothing in Windows is changed. Without such a rule, Windows asks about vatSys, as it does for any program.

## Settings

`VSCSExtension.json` in the vatSys Files folder:

| Setting | Default | |
|---|---|---|
| `Port` | 9610 | vacs uses 9600 |
| `AllowRemoteAccess` | false | Serve to other devices on the network. The Remote Control settings tab's checkbox turns it on. |
| `AlwaysOnTop` | false | Keep the VSCS window above other windows: the Display tab's Always on Top key. |
| `AccessKey` | none | The secret other devices need, carried by the QR code. Made new each time access from other devices is turned on, and deleted when it is turned off. |
| `OpenOnStart` | true | Open our VSCS, and hide vatSys's, when vatSys starts |
| `Playback` | | The settings' Play Back tab: replay volume and speed, how long transmissions and line calls are kept, and the Replay keybinds (set in vatSys's Keyboard window). |
| `Alerts` | | The Alerts tab: Blocked (`ShowBlocked`, `BlockedTone`) and the handoff alert. |
| `Effects` | | The Effects tab: pausing media and lowering Discord's volume while the radio is busy, and the mains background noise on the controller's transmissions (on by default). |

## Constraints

- **Chromium 94.** vatSys ships CefSharp 94, so the UI is built for `chrome94`, and uses Tailwind CSS 3 (Tailwind 4
  needs Chrome 111 or later).
- **vatSys's UI thread.** vatSys raises its events there, and its lines, frequencies, and windows must only be used
  from there. `VatSysThread` marshals the commands that arrive on the web server's threads.
- **Internals.** Everything is vatSys's public plugin API, except hiding the VSCS window (`MMI.VSCSWindow`, found by
  reflection), sending frequency text, some audio settings, the ATIS monitor, and the recording hooks (below). If a
  vatSys update changes them, the window is left alone, and the others say they are not available; recording turns
  itself off and says why, and the rest of the VSCS carries on.
- **Audio settings.** The settings' Audio tab (volumes and devices) is vatSys's own, set as vatSys's audio
  settings window sets them, so vatSys keeps them: the frequencies and microphone (`AFV.OuputVolume`/`InputVolume`,
  -18 to +18 dB), the calls (`Mumble.Volume`, 0 to 2), the tones and alerts (`Audio`'s sounds engines, 0 to 1.5), and
  `Audio.SetInputDevice`/`SetOutputDevice`. The speaker is one of vatSys's additional device pairs, output only and
  marked `Speaker`: made empty and then given its output (`SetAdditionalDevicePair`), as vatSys's Add key and output
  list do, and removed with `RemoveAdditionalDevicePair`. Realistic HF is `SetUseHFSquelch(false)`. As in vatSys's
  window, adding or removing a pair and changing realistic HF are refused while `AFV.IsConnected`. All but the AFV
  volumes are internal, so are found by reflection. Further device pairs, and PTT keys, stay in vatSys's own settings.
- **Windows menu.** "VSCS Extension" shows or hides our VSCS with its frequency chat (hidden, not closed). "Default
  VSCS" shows or hides vatSys's own, which ours only hides: shown from the menu, it stays shown. Each is ticked while
  showing.
- **Observers.** Connected as an observer (vatSys's `Network.ValidATC` false), the controller may listen but not
  transmit, as in vatSys's own VSCS: TX and push to talk are refused (the session's `canTransmit` greys them in the UI),
  TX is turned off on connecting as one, and the frequency chat cannot send. Observer callsigns (`_OBS`) are not
  offered as the position's stations.
- **Frequency chat.** The chat window replaces the text box of vatSys's hidden VSCS window. It shows
  `Network.NewRadioMessage`, and sends as that text box did: vatSys's `Network.SendRadioMessage` (found by
  reflection) on the frequencies transmitting, with direct text set, so vatSys sends it and does not open its current
  messages window. A message not starting with the selected aircraft's callsign gets "ACID, " in front
  (`FrequencyText.AddressTo`). The callsign is the selected track's (radar or ground) flight data record, or its
  pilot. It is as wide as it needs, and gone with no aircraft selected, after connecting or disconnecting, or when
  middle-clicked, until the selection changes. New messages flash the window's title bar, as vatSys's chat windows
  do. It cannot be closed.

## Next

1. More of the vacs UI: settings, the dial pad and telephone directory, split view.
2. If vatSys's lines are not enough (calls outside the profile, conferences), add our own calling system as a second
   coordination provider.

## Direct access tabs

The direct access keys are paged by tabs. An `IDirectAccessLayout` (Core) arranges the lines into `DirectAccessTab`s: a
grid of rows by columns, and keys that each name a line and, optionally, a fixed cell. `DirectAccessPlacement.Place`
then gives every key its cell: it drops keys for lines that are not there and keys outside the grid or on a taken
cell, fills the free cells down each column and then across, and continues a full tab on more tabs ("COORD 2"). The
UI takes the keys in that order (down each column of the grid, then across) and flows them, as fixed-size squares,
into as many rows and columns as fit its panel; when they do not all fit, the last cell is a key to the next page.

The default layout, `VatSysPagesLayout`, puts all of vatSys's lines on a single COORD tab, a 6 by 5 grid. A layout
from the config file, with its own tabs and fixed positions on each, can replace it through `CoordinationService`'s
constructor without changing the UI.

The UI shows the tabs along the bottom of the keys, and filters down their right: ALL, ENR (CTR, FSS, RDO), TCU (APP,
DEP, FMP), AD (TWR, GND, DEL, RMP) and ATIS, which go by each line's `facility`. Under a filter, the UI shows only the
matching keys of the chosen tab. The ATIS monitor keys are on no tab (`VatSysPagesLayout` leaves them out, as they come
and go with the ATISes on the air): only the ATIS filter shows them, all of them, after the tab's own ATIS keys. The
radio panel beside the keys has a single Radio tab for now.

## ATIS monitor

A key for each voice ATIS on the air listens to it, one at a time: the controller's own ATISes (up to four) in the
hotline colour, and every other ATIS within visibility range in the coldline colour, both from the profile. The ATIS
heard takes the open colour (open hotline or open coldline). Pressing another key moves the monitor to that ATIS;
pressing the one heard stops it. vatSys's own Monitor ATIS key can only ever play the controller's first ATIS.

- **Core** (`Core/Atis`): `AtisMonitorService` is an `ICoordinationProvider` whose lines are `LineType.AtisMonitor`
  (ID: the ATIS's callsign; label: the aerodrome, and the letter for the controller's own; `own` for the controller's;
  facility `atis`), connected while heard. `Call` listens, `HangUp` stops, `Answer` does nothing. They are not calls:
  `CallHistory` leaves them out, the END key (`HangUpAll`) leaves an ATIS heard, and the UI keeps them out of the call
  queue and the mini key. Every 250 ms it reads the ATISes (`IAtisProvider`) and makes the monitor listen to the ATIS
  chosen, whatever happened in between; when that ATIS goes off the air, listening stops. Until a key is pressed, the
  monitor is left as it is (an ATIS heard through vatSys's own key shows as heard). If following the ATISes fails, the
  keys go until vatSys restarts, and the error is logged once.
- **vatSys** (`VatSys/VatSysAtisProvider`): the controller's own ATISes are those whose voice is uploaded to Audio for
  VATSIM (`AFV.atisBotCallsigns`), with the frequency, place and letter of their network connections (`Network.Atis`,
  `AtisConnection`). The others are the `_ATIS` callsigns of `Network.GetOnlineATCs`, which vatSys has only for those
  within visibility range, on their first frequency (`AtisFrequencies.FromNetwork`). Each is heard from its aerodrome
  (`Airspace2.GetAirport`), where the ATIS plugin puts its voice, else from where it is on the network. There is one
  monitor, `Audio.VSCSATISMonitor`, which vatSys sets up only for the controller's first ATIS. To listen to another,
  the provider makes a new one, as vatSys does (`VSCSFrequency("<callsign> ATIS", Hz)` with one transceiver 100 m above
  the ground), assigns it, and only then turns its `Receive` on: assigning it hooks vatSys's handler that tells Audio
  for VATSIM. Stopping turns `Receive` off and gives back the monitor vatSys would have (its first ATIS's, not
  listening, or none). All of this is internal, found by reflection; if anything is missing, it says so once and there
  are no ATIS keys.
- **Recording**: an ATIS's voice (an Audio for VATSIM bot with the ATIS's callsign) is never recorded and never blocks
  (`ReceiverTap`), so an ATIS heard does not fill PLAY BACK or set off the media effects.
- The ATIS plugin's own Monitor keys (4.7.1 and later) are on vatSys's VSCS window, which ours hides. Used together
  from the Default VSCS, the two would each take the monitor back.

## Recording, replay and alerts

Ported from [Say-Again](https://github.com/Verbjimtim/Say-Again) (MIT, © Verbjimtim; the licence is in
`source/LICENSE-Say-Again.txt`). The extension keeps the last few minutes of the controller's frequencies and
lines in memory, so they can be heard again. Each part is a feature of its own in Core (no vatSys references), which
reaches vatSys through the providers like the rest.

Terms: a **transmission** is a radio transmission, received or the controller's own; a **call** is a ground-to-ground
call on a hotline or coldline (a line call). A **recording** is either, as PLAY BACK lists them (the UI calls them
records).


- **Playback** (`Core/Playback`): `PlaybackService` records, stores and replays transmissions and line calls (SAY AGAIN and
  PLAY BACK). One `ClipStore` keeps both, each kind for its own time, and one `ClipFinalizer` writes to it. One
  `Replayer` replays one recording at a time, through one output per mix, as vatSys mixes the frequencies and the
  lines apart. It follows transmitting through `IRadioProvider`, and the lines through `CoordinationService`.
- **AFK** (`Core/Afk`): `AfkService` turns Request Break on and off through `IRequestBreak`, and turns AFK off when
  the controller turns Request Break off. It keeps the recent times away, which the UI marks in the PLAY BACK list.
- **Alerts** (`Core/Alerts`): `AlertService` shows and sounds Blocked, and plays the handoff tones through
  `IAlertOutput`.
- **Audio effects** (`Core/Audio`): `AudioEffects` pauses media and lowers Discord's volume while the radio is busy.
- **How they're wired**: the parts take what they need in their constructors, not callbacks. Recordings go to an
  `IRecordingSink` (`ClipFinalizer` stores them; `CoordConversation` joins line speech into line calls first). The time
  comes from `TimeProvider`, so the tests can move it. What happened goes on `IMessageBus`, a small in-process bus
  (`Core/Messaging`): a recorder publishes `IncomingTransmissionStarted` and `LineSpeechStarted` (a replay stops, when the
  settings say so), a receiver tap publishes `BlockingStarted` and `BlockingEnded` (`AlertService` shows the first
  station to block each transmission, and the frequencies flash red), and `AfkService` publishes `AfkChanged` (new
  recordings are held while away, and the hub tells the UIs). A subscription lasts until it is disposed. Publishing
  only adds the message to a channel: the handlers run later, one at a time and in order, on the bus's own loop, so a
  publisher on an audio thread never runs them. The hub's own events to the UIs are still C# events. MediatR is used only for
  messages to and from other vatSys plugins. Whether a transmission is being received, for the media effects, comes
  from the receivers through `IFrequencyReceivers` on `PlaybackService`. `VatSysHooks` ticks the three hooks on one
  timer, and `AudioEffects` ticks Pause Media and Duck Discord on another.
- **Extension** (`VSCSExtension/VatSys/Hooks`): `VatSysHooks` hooks vatSys, feeds the features, and undoes every hook
  in `Stop`. `VatSysBridge` holds the reflection into vatSys, Audio for VATSIM and Mumble. `VatSysRequestBreak` reaches
  Request Break, and the radio provider gives who is being received on each frequency. The PLAY BACK
  page highlights the transmissions of the pilot selected on the radar (`ISelectedPilotProvider`), which the hub sends.
- **UI**: the SAY AGAIN, PLAY BACK and AFK keys (`FunctionKeys.tsx`), the PLAY BACK window (`PlaybackPage.tsx`: each
  record's type (Rx, Tx, or Ph for a line call), start time and ID (the frequencies and who was on them, the other
  party's position ID, or CONF), in the call list's table (`List.tsx`), and Play, Play continuous, Stop and DELETE
  ALL, which asks first), the red flash on a blocked frequency (`RadioPage.tsx`), and the settings' Play Back, Alerts
  and Effects tabs (`settings/PlayBackSettings.tsx`, `AlertSettings.tsx`, `EffectsSettings.tsx`). A recording lists its
  participants by kind: a callsign (and a controller's position ID) on a frequency, or a position ID on a line call.
  The controller's own transmission has one on each frequency it went out on, which the UI shows together
  (`recordings.ts`).

What it hooks, none of it public API:

| What | How |
|---|---|
| Transmissions received | A tap on each Audio for VATSIM receiver, in the client's soundcard mixer. Who transmitted comes from the receiver |
| Blocked (a station transmitting at the same time as the controller) | The same receivers, while transmitting: Audio for VATSIM drops that audio unheard, so the tap keeps it |
| Line calls | vatSys's Mumble client (both sides mixed) |
| The controller's own transmissions, and the mains background noise | Audio for VATSIM's microphone mix |
| Replay | A player added to vatSys's own output mixers, so it is heard where the radio is |
| The keybinds | Two rows (Replay Last, Replay Coord) added to vatSys's Keyboard window, read with DirectInput |

Privacy: the audio is kept only in memory (Opus, at 8 kHz), for at most 5 minutes (frequencies) and 10 minutes (lines),
and is wiped when vatSys disconnects. It is never written to disk, never sent to the UI, and no callsign or frequency is
logged. The UI gets only the list.

Build: vatSys's own assemblies (NAudio, GeoVR, MumbleSharp, SharpDX, Newtonsoft.Json) are referenced from the vatSys
folder and never merged: the replay player must be vatSys's NAudio type to go into vatSys's mixers. The build tells
ILRepack where they are. Concentus (the Opus codec) is merged.

Recording must not run twice: if the Say Again plugin is also loaded, the extension's recording, alerts and effects
turn off, and it says so.
