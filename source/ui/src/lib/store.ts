import {create} from "zustand";
import type {Filter} from "./filters.ts";
import {emitInputLevel} from "./input-level.ts";
import {transport} from "./transport.ts";
import type {
    AfkState,
    AlertSettings,
    AudioDevices,
    AudioKeys,
    AudioVolumes,
    BlockedState,
    CallRecord,
    Command,
    CoordinationLine,
    DirectAccessTab,
    EffectsSettings,
    LineColours,
    LineKey,
    PlaybackSettings,
    PlaybackState,
    RadioStation,
    Recording,
    RemoteAccessInfo,
    SelectedPilot,
    SessionInfo,
    StateSnapshot,
} from "./types.ts";

/** A menu shown over the main area, as in the vacs client: the settings, the telephone page, or the PLAY BACK list. */
export type Menu = "settings" | "telephone" | "playback";

type VscsState = {
    /** The WebSocket to the extension is open and the state has loaded. */
    linked: boolean;
    session: SessionInfo;
    /** The pilot selected on the radar, or null. */
    selectedPilot: SelectedPilot | null;
    lines: CoordinationLine[];
    /** The direct access tabs, with their keys at their cells. */
    tabs: DirectAccessTab[];
    /** The ID of the chosen tab. The first tab, if it is not there. */
    activeTab: string | undefined;
    stations: RadioStation[];
    transmitting: boolean;
    audioKeys: AudioKeys;
    /** The calls of this session, newest first. */
    calls: CallRecord[];
    /** The direct access filter (the tabs down the right of the keys): which kinds of position show. */
    filter: Filter;
    /** The open menu, if any, over the panels. */
    menu: Menu | undefined;
    /** The line keys' colours, from the vatSys profile. */
    lineColours: LineColours;
    /** The zoom of the UI, where 1 is the size of the vacs client. */
    zoom: number;
    /** The window, or the browser, is full screen. */
    fullscreen: boolean;
    /** The vatSys window is kept above other windows. */
    alwaysOnTop: boolean;
    /** The vatSys window is shrunk to one key (mini mode). */
    mini: boolean;
    /** The ID of the frequency the last transmission was received on, if any since the UI linked. */
    lastReceived: string | undefined;
    /** The last error from a command, shown in the info grid until the next command. */
    error: string | undefined;
    /**
     * vatSys's volumes, audio devices, and access from other devices, once the settings have asked for them. Every
     * UI is told when any changes them, so each settings page follows the others.
     */
    volumes: AudioVolumes | undefined;
    audioDevices: AudioDevices | undefined;
    remoteAccess: RemoteAccessInfo | undefined;
    /** Recording and replay, for the SAY AGAIN key and PLAY BACK. Undefined until the state has loaded. */
    playback: PlaybackState | undefined;
    /** The PLAY BACK list, newest first. */
    playbackRecordings: Recording[];
    /** AFK (away from keyboard) is on. */
    afk: AfkState;
    /** Who blocked the controller, and where (the SAY AGAIN key shows BLOCKED, and the frequencies flash red). */
    blocked: BlockedState;
    /** Each feature's settings, once the state has loaded. */
    playbackSettings: PlaybackSettings | undefined;
    alertSettings: AlertSettings | undefined;
    effectsSettings: EffectsSettings | undefined;
};

const NOT_BLOCKED: BlockedState = {transmission: null, frequencies: []};

/** The colours of vatSys's own profile, until the extension sends the profile's (or if it has none). */
export const DEFAULT_LINE_COLOURS: LineColours = {
    hotline: "#ebeb00",
    openHotline: "#00eb00",
    coldline: "#00ebeb",
    openColdline: "#5b447a",
};

// The UI's own view of the window, kept when the link to the extension drops
type ViewState = "filter" | "zoom" | "fullscreen" | "alwaysOnTop" | "mini";

// Everything that comes from the extension, and the menus and errors over it: what the UI shows while not linked
const UNLINKED: Omit<VscsState, ViewState> = {
    linked: false,
    session: {connected: false, callsign: null, canTransmit: false, positionId: null},
    selectedPilot: null,
    lines: [],
    tabs: [],
    activeTab: undefined,
    stations: [],
    lastReceived: undefined,
    transmitting: false,
    audioKeys: {muteInput: false, speakerTones: false},
    calls: [],
    menu: undefined,
    lineColours: DEFAULT_LINE_COLOURS,
    error: undefined,
    volumes: undefined,
    audioDevices: undefined,
    remoteAccess: undefined,
    playback: undefined,
    playbackRecordings: [],
    afk: {on: false, periods: []},
    blocked: NOT_BLOCKED,
    playbackSettings: undefined,
    alertSettings: undefined,
    effectsSettings: undefined,
};

export const useVscsStore = create<VscsState>()(() => ({
    ...UNLINKED,
    filter: "all",
    zoom: 1,
    fullscreen: false,
    alwaysOnTop: false,
    mini: false,
}));

/** The UI is in the vatSys window (?desktop), not a browser. */
export const isDesktopWindow = new URLSearchParams(window.location.search).has("desktop");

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

/** Shrinks the vatSys window to one key, or gives it back its size. */
export const setMini = (value: boolean) =>
    run(async () => useVscsStore.setState({mini: await transport.invoke<boolean>("window_set_mini", {value})}));

export const setAfk = (value: boolean) => run(() => transport.invoke("afk_set", {value}));

type FeatureSettings = {
    playbackSettings: PlaybackSettings;
    alertSettings: AlertSettings;
    effectsSettings: EffectsSettings;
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
            switch (name) {
                case "session":
                    useVscsStore.setState({session: payload as SessionInfo});
                    break;
                case "radar:selected_pilot":
                    useVscsStore.setState({selectedPilot: payload as SelectedPilot | null});
                    break;
                case "coordination:lines":
                    useVscsStore.setState({lines: payload as CoordinationLine[]});
                    break;
                case "coordination:tabs":
                    useVscsStore.setState({tabs: payload as DirectAccessTab[]});
                    break;
                case "radio:stations":
                    useVscsStore.setState(state => {
                        const stations = payload as RadioStation[];
                        // A frequency that has started receiving is where the last transmission was received
                        const started = stations.find(
                            s => s.receiving && !state.stations.some(old => old.id === s.id && old.receiving),
                        );
                        return {stations, lastReceived: started?.id ?? state.lastReceived};
                    });
                    break;
                case "window:mini":
                    if (isDesktopWindow) {
                        useVscsStore.setState({mini: payload as boolean});
                    }
                    break;
                case "window:always_on_top":
                    useVscsStore.setState({alwaysOnTop: payload as boolean});
                    break;
                case "audio:volumes":
                    useVscsStore.setState({volumes: payload as AudioVolumes});
                    break;
                case "audio:devices":
                    useVscsStore.setState({audioDevices: payload as AudioDevices});
                    break;
                case "remote_access":
                    useVscsStore.setState({remoteAccess: payload as RemoteAccessInfo});
                    break;
                case "audio:input_level":
                    emitInputLevel(payload as number);
                    break;
                case "calls:history":
                    useVscsStore.setState({calls: payload as CallRecord[]});
                    break;
                case "radio:transmitting":
                    useVscsStore.setState({transmitting: payload as boolean});
                    break;
                case "audio:keys":
                    useVscsStore.setState({audioKeys: payload as AudioKeys});
                    break;
                case "audio:effects":
                    useVscsStore.setState({effectsSettings: payload as EffectsSettings});
                    break;
                case "playback:state":
                    useVscsStore.setState({playback: payload as PlaybackState});
                    break;
                case "playback:recordings":
                    useVscsStore.setState({playbackRecordings: payload as Recording[]});
                    break;
                case "playback:settings":
                    useVscsStore.setState({playbackSettings: payload as PlaybackSettings});
                    break;
                case "afk":
                    useVscsStore.setState({afk: payload as AfkState});
                    break;
                case "alerts:blocked":
                    useVscsStore.setState({blocked: payload as BlockedState});
                    break;
                case "alerts:settings":
                    useVscsStore.setState({alertSettings: payload as AlertSettings});
                    break;
                case "window:fullscreen":
                    // Only about the vatSys window. A browser follows its own full screen.
                    if (isDesktopWindow) {
                        useVscsStore.setState({fullscreen: payload as boolean});
                    }
                    break;
            }
        },
    });
}
