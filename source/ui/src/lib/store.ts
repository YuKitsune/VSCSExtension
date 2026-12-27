import {create} from "zustand";
import {directAccessTabs} from "./direct-access.ts";
import {afkEvents, afkUnlinked, type AfkFeatureState} from "./features/afk.ts";
import {alertsEvents, alertsUnlinked, type AlertsState} from "./features/alerts.ts";
import {atisEvents, atisUnlinked, type AtisState} from "./features/atis.ts";
import {audioEvents, audioUnlinked, type AudioState} from "./features/audio.ts";
import {
    coordinationEvents,
    coordinationUnlinked,
    DEFAULT_LINE_COLOURS,
    type CoordinationState,
} from "./features/coordination.ts";
import type {EventHandlers} from "./features/feature.ts";
import {playbackEvents, playbackUnlinked, type PlaybackFeatureState} from "./features/playback.ts";
import {radioEvents, radioUnlinked, type RadioState} from "./features/radio.ts";
import {remoteAccessEvents, remoteAccessUnlinked, type RemoteAccessState} from "./features/remote-access.ts";
import {sessionEvents, sessionUnlinked, type SessionState} from "./features/session.ts";
import {uiPreferencesEvents, uiPreferencesUnlinked, type UiPreferencesState} from "./features/ui.ts";
import {isDesktopWindow, windowEvents, windowInitial, type WindowState} from "./features/window.ts";
import type {Filter} from "./filters.ts";
import {transport} from "./transport.ts";
import type {
    AlertSettings,
    AtisMonitor,
    Command,
    CoordinationLine,
    CoordinationSettings,
    EffectsSettings,
    LineColours,
    LineKey,
    PlaybackSettings,
    RadioStation,
    StateSnapshot,
    UiPreferences,
} from "./types.ts";

export {DEFAULT_LINE_COLOURS} from "./features/coordination.ts";
export {isDesktopWindow} from "./features/window.ts";

/** A menu shown over the main area, as in the vacs client: the settings, the telephone page, or the PLAY BACK list. */
export type Menu = "settings" | "telephone" | "playback";

// Each feature's state is in its file in features/, with what it is while not linked and how it follows the events
type VscsState = SessionState &
    CoordinationState &
    RadioState &
    AudioState &
    PlaybackFeatureState &
    AlertsState &
    AfkFeatureState &
    AtisState &
    RemoteAccessState &
    UiPreferencesState &
    WindowState & {
        /** The WebSocket to the extension is open and the state has loaded. */
        linked: boolean;
        /** The direct access filter (the tabs down the right of the keys): which kinds of position show. */
        filter: Filter;
        /** The open menu, if any, over the panels. */
        menu: Menu | undefined;
        /** The last error from a command, shown in the info grid until the next command. */
        error: string | undefined;
    };

// The UI's own view, kept when the link to the extension drops
type ViewState = keyof WindowState | "filter";

// Everything that comes from the extension, and the menus and errors over it: what the UI shows while not linked
const UNLINKED: Omit<VscsState, ViewState> = {
    ...sessionUnlinked,
    ...coordinationUnlinked,
    ...radioUnlinked,
    ...audioUnlinked,
    ...playbackUnlinked,
    ...alertsUnlinked,
    ...afkUnlinked,
    ...atisUnlinked,
    ...remoteAccessUnlinked,
    ...uiPreferencesUnlinked,
    linked: false,
    menu: undefined,
    error: undefined,
};

// Every feature's events, by name
const EVENTS: EventHandlers<VscsState> = {
    ...sessionEvents,
    ...coordinationEvents,
    ...radioEvents,
    ...audioEvents,
    ...playbackEvents,
    ...alertsEvents,
    ...afkEvents,
    ...atisEvents,
    ...remoteAccessEvents,
    ...uiPreferencesEvents,
    ...windowEvents,
};

export const useVscsStore = create<VscsState>()(() => ({
    ...UNLINKED,
    ...windowInitial,
    filter: "all",
}));

export const openMenu = (menu: Menu) => useVscsStore.setState({menu});

export const closeMenu = () => useVscsStore.setState({menu: undefined});

export const setError = (e: unknown) => useVscsStore.setState({error: e instanceof Error ? e.message : String(e)});

async function run(action: () => Promise<unknown>) {
    useVscsStore.setState({error: undefined});
    try {
        await action();
    } catch (e) {
        setError(e);
    }
}

export const call = (key: LineKey) => run(() => transport.invoke("coordination_call", {...key}));
export const clearCalls = () => run(() => transport.invoke("calls_clear"));
export const answer = (key: LineKey) => run(() => transport.invoke("coordination_answer", {...key}));
export const hangUp = (key: LineKey) => run(() => transport.invoke("coordination_hangup", {...key}));
export const hangUpAll = () => run(() => transport.invoke("coordination_hangup_all"));

export const setReceive = (station: RadioStation, value: boolean) =>
    run(() => transport.invoke("radio_set_rx", {id: station.id, value}));

export const setTransmit = (station: RadioStation, value: boolean) =>
    run(() => transport.invoke("radio_set_tx", {id: station.id, value}));
// Cross-coupling is on or off for every frequency at once
export const coupleFrequencies = () => run(() => transport.invoke("radio_couple"));
export const uncoupleFrequencies = () => run(() => transport.invoke("radio_uncouple"));

export const removeStation = (station: RadioStation) => run(() => transport.invoke("radio_remove", {id: station.id}));

// Recording and replay. Each command does one thing: the keys choose which, from what is playing (playback.playing).
export const playRecording = (id: number, continuous: boolean) =>
    run(() => transport.invoke("playback_play", {id, continuous}));
export const playLatest = () => run(() => transport.invoke("playback_play_latest"));
export const pausePlayback = () => run(() => transport.invoke("playback_pause"));
export const resumePlayback = () => run(() => transport.invoke("playback_resume"));
export const stopPlayback = () => run(() => transport.invoke("playback_stop"));
export const deleteAllRecordings = () => run(() => transport.invoke("playback_delete_all"));

export const setMuteInput = (value: boolean) => run(() => transport.invoke("audio_set_mute_input", {value}));

export const setSpeakerTones = (value: boolean) =>
    run(() => transport.invoke("audio_set_speaker_tones", {value}));

// All the VSCS's audio on the speaker too (SPEAKER ALL), not only its tones
export const sendAllAudioToSpeaker = () => run(() => transport.invoke("audio_send_all_to_speaker"));
export const stopSendingAllAudioToSpeaker = () => run(() => transport.invoke("audio_stop_sending_all_to_speaker"));

/** Shrinks the vatSys window to one key, or gives it back its size. */
export const setMini = (value: boolean) =>
    run(async () => useVscsStore.setState({mini: await transport.invoke<boolean>("window_set_mini", {value})}));

export const setAfk = (value: boolean) => run(() => transport.invoke("afk_set", {value}));

// The ATIS monitor. Each command does one thing: the key chooses which, from whether its ATIS is received.
export const listenToAtis = (callsign: string) => run(() => transport.invoke("atis_listen", {callsign}));
export const stopListeningToAtis = () => run(() => transport.invoke("atis_stop_listening"));

/** What pressing a key bound to an ATIS monitor does: listen to its ATIS, or stop listening if it is the one received. */
export const pressAtisMonitor = (monitor: AtisMonitor) =>
    monitor.isReceiving ? stopListeningToAtis() : listenToAtis(monitor.callsign);

type FeatureSettings = {
    playbackSettings: PlaybackSettings;
    alertSettings: AlertSettings;
    effectsSettings: EffectsSettings;
    uiPreferences: UiPreferences;
    coordinationSettings: CoordinationSettings;
};

/** Changes a feature's settings: shown at once, then as the extension applied them (in range). */
function changeSettings<K extends keyof FeatureSettings>(
    key: K,
    command: Command,
    change: Partial<FeatureSettings[K]>,
) {
    const current = useVscsStore.getState()[key] as FeatureSettings[K] | undefined;
    if (current === undefined) return;

    const settings = {...current, ...change};
    useVscsStore.setState({[key]: settings});
    return run(async () => {
        try {
            useVscsStore.setState({[key]: await transport.invoke<FeatureSettings[K]>(command, {settings})});
        } catch (e) {
            useVscsStore.setState({[key]: current});
            throw e;
        }
    });
}

export const changePlaybackSettings = (change: Partial<PlaybackSettings>) =>
    changeSettings("playbackSettings", "playback_set_settings", change);
export const changeAlertSettings = (change: Partial<AlertSettings>) =>
    changeSettings("alertSettings", "alerts_set_settings", change);
export const changeEffectsSettings = (change: Partial<EffectsSettings>) =>
    changeSettings("effectsSettings", "audio_set_effects", change);
export const changeUiPreferences = (change: Partial<UiPreferences>) =>
    changeSettings("uiPreferences", "ui_set_preferences", change);
export const changeCoordinationSettings = (change: Partial<CoordinationSettings>) =>
    changeSettings("coordinationSettings", "coordination_set_settings", change);

// Choosing a tab or a filter closes the menu over the keys, as in the vacs client
export const chooseTab = (id: string) => useVscsStore.setState({activeTab: id, menu: undefined});

export const chooseFilter = (filter: Filter) => useVscsStore.setState({filter, menu: undefined});

/**
 * What pressing a line's key does, like a VACS direct access key: call an idle line, answer an incoming call, and
 * end an outgoing or connected call.
 */
export function pressLine(line: CoordinationLine) {
    switch (line.state) {
        case "idle":
            return call(line.key);
        case "incoming":
            return answer(line.key);
        case "outgoing":
        case "connected":
            return hangUp(line.key);
    }
}

export function connectToExtension() {
    transport.start({
        onOpen: async () => {
            try {
                const {playback, alerts, effects, ...snapshot} = await transport.invoke<
                    StateSnapshot & {lineColours: LineColours | null}
                >("state_get");
                useVscsStore.setState({
                    ...snapshot,
                    tabs: directAccessTabs(snapshot.lines),
                    lineColours: snapshot.lineColours ?? DEFAULT_LINE_COLOURS,
                    playback: playback.state,
                    playbackRecordings: playback.recordings,
                    playbackSettings: playback.settings,
                    blocked: alerts.blocked,
                    alertSettings: alerts.settings,
                    effectsSettings: effects,
                    lastReceived: snapshot.stations.find(s => s.receiving)?.id,
                    linked: true,
                });
                if (isDesktopWindow) {
                    useVscsStore.setState({
                        fullscreen: await transport.invoke<boolean>("window_get_fullscreen"),
                        zoom: await transport.invoke<number>("window_get_zoom"),
                        alwaysOnTop: await transport.invoke<boolean>("window_get_always_on_top"),
                        mini: await transport.invoke<boolean>("window_get_mini"),
                    });
                }
            } catch (e) {
                setError(e);
            }
        },
        // Nothing from the extension stays on show once the link drops: it may have changed, or gone, meanwhile
        onClose: () => useVscsStore.setState(UNLINKED),
        onEvent: (name, payload) => {
            const change = EVENTS[name]?.(payload, useVscsStore.getState());
            if (change !== undefined) {
                useVscsStore.setState(change);
            }
        },
    });
}
