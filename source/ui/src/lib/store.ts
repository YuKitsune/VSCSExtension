import {create} from "zustand";
import type {Filter} from "./filters.ts";
import {emitInputLevel} from "./input-level.ts";
import {transport} from "./transport.ts";
import type {
    AudioDevices,
    AudioVolumes,
    CallRecord,
    CoordinationLine,
    DirectAccessTab,
    LineColours,
    LineKey,
    RadioStation,
    RemoteAccessInfo,
    SayAgainRow,
    SayAgainSettings,
    SayAgainState,
    SessionInfo,
    StateSnapshot,
} from "./types.ts";

/** A menu shown over the main area, as in the vacs client: the settings, the telephone page, or Say Again's PLAY
 * BACK list. */
export type Menu = "settings" | "telephone" | "playback";

type VscsState = {
    /** The WebSocket to the extension is open and the state has loaded. */
    linked: boolean;
    session: SessionInfo;
    lines: CoordinationLine[];
    /** The direct access tabs, with their keys at their cells. */
    tabs: DirectAccessTab[];
    /** The ID of the chosen tab. The first tab, if it is not there. */
    activeTab: string | undefined;
    stations: RadioStation[];
    transmitting: boolean;
    /** Cross-coupling (CPL): the frequencies with TX on are joined. */
    crossCoupled: boolean;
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
    /** The last error from a command, shown in the info grid until the next command. */
    error: string | undefined;
    /**
     * vatSys's volumes, audio devices, and access from other devices, once the settings have asked for them. Every
     * UI is told when any changes them, so each settings page follows the others.
     */
    volumes: AudioVolumes | undefined;
    audioDevices: AudioDevices | undefined;
    remoteAccess: RemoteAccessInfo | undefined;
    /** Say Again's state, or undefined if the extension has no Say Again. */
    sayAgain: SayAgainState | undefined;
    /** The PLAY BACK list, newest first. */
    sayAgainCalls: SayAgainRow[];
    sayAgainSettings: SayAgainSettings | undefined;
};

/** The colours of vatSys's own profile, until the extension sends the profile's (or if it has none). */
export const DEFAULT_LINE_COLOURS: LineColours = {
    hotline: "#ebeb00",
    openHotline: "#00eb00",
    coldline: "#00ebeb",
    openColdline: "#5b447a",
};

export const useVscsStore = create<VscsState>()(() => ({
    linked: false,
    session: {connected: false, callsign: null, canTransmit: false},
    lines: [],
    tabs: [],
    activeTab: undefined,
    stations: [],
    transmitting: false,
    crossCoupled: true,
    calls: [],
    filter: "all",
    menu: undefined,
    lineColours: DEFAULT_LINE_COLOURS,
    zoom: 1,
    fullscreen: false,
    alwaysOnTop: false,
    error: undefined,
    volumes: undefined,
    audioDevices: undefined,
    remoteAccess: undefined,
    sayAgain: undefined,
    sayAgainCalls: [],
    sayAgainSettings: undefined,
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
export const setCrossCoupled = (value: boolean) => run(() => transport.invoke("radio_set_cross_coupled", {value}));

export const setTransmit = (station: RadioStation, value: boolean) =>
    run(() => transport.invoke("radio_set_tx", {id: station.id, value}));
export const removeStation = (station: RadioStation) => run(() => transport.invoke("radio_remove", {id: station.id}));

// Say Again. The SAY AGAIN key plays the newest call from someone else on a frequency; pressed again, it pauses, then
// resumes. The PLAY BACK keys act on the chosen call (id), or without one on what is playing, or the newest call.
export const pressSayAgain = () => run(() => transport.invoke("sayagain_press"));
export const playPause = (id?: number) => run(() => transport.invoke("sayagain_play_pause", {id: id ?? null}));
export const playContinuous = (id?: number) =>
    run(() => transport.invoke("sayagain_play_continuous", {id: id ?? null}));
export const playPrevious = (id?: number) => run(() => transport.invoke("sayagain_previous", {id: id ?? null}));
export const playNext = (id?: number) => run(() => transport.invoke("sayagain_next", {id: id ?? null}));
export const stopPlayback = () => run(() => transport.invoke("sayagain_stop"));
export const skip = (seconds: number) => run(() => transport.invoke("sayagain_skip", {seconds}));
export const setAfk = (value: boolean) => run(() => transport.invoke("sayagain_set_afk", {value}));
export const deleteAllCalls = () => run(() => transport.invoke("sayagain_delete_all"));

/** Changes Say Again's settings: shown at once, then as the extension applied them (in range). */
export function changeSayAgainSettings(change: Partial<SayAgainSettings>) {
    const current = useVscsStore.getState().sayAgainSettings;
    if (current === undefined) return;

    const settings = {...current, ...change};
    useVscsStore.setState({sayAgainSettings: settings});
    return run(async () => {
        try {
            useVscsStore.setState({
                sayAgainSettings: await transport.invoke<SayAgainSettings>("sayagain_set_settings", {settings}),
            });
        } catch (e) {
            useVscsStore.setState({sayAgainSettings: current});
            throw e;
        }
    });
}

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
                const {sayAgain, ...snapshot} = await transport.invoke<
                    StateSnapshot & {lineColours: LineColours | null}
                >("state_get");
                useVscsStore.setState({
                    ...snapshot,
                    lineColours: snapshot.lineColours ?? DEFAULT_LINE_COLOURS,
                    sayAgain: sayAgain?.state,
                    sayAgainCalls: sayAgain?.calls ?? [],
                    sayAgainSettings: sayAgain?.settings,
                    linked: true,
                });
                if (isDesktopWindow) {
                    useVscsStore.setState({
                        fullscreen: await transport.invoke<boolean>("window_get_fullscreen"),
                        zoom: await transport.invoke<number>("window_get_zoom"),
                        alwaysOnTop: await transport.invoke<boolean>("window_get_always_on_top"),
                    });
                }
            } catch (e) {
                setError(e);
            }
        },
        onClose: () => useVscsStore.setState({linked: false}),
        onEvent: (name, payload) => {
            switch (name) {
                case "session":
                    useVscsStore.setState({session: payload as SessionInfo});
                    break;
                case "coordination:lines":
                    useVscsStore.setState({lines: payload as CoordinationLine[]});
                    break;
                case "coordination:tabs":
                    useVscsStore.setState({tabs: payload as DirectAccessTab[]});
                    break;
                case "radio:stations":
                    useVscsStore.setState({stations: payload as RadioStation[]});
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
                case "radio:cross_coupled":
                    useVscsStore.setState({crossCoupled: payload as boolean});
                    break;
                case "radio:transmitting":
                    useVscsStore.setState({transmitting: payload as boolean});
                    break;
                case "sayagain:state":
                    useVscsStore.setState({sayAgain: payload as SayAgainState});
                    break;
                case "sayagain:calls":
                    useVscsStore.setState({sayAgainCalls: payload as SayAgainRow[]});
                    break;
                case "sayagain:settings":
                    useVscsStore.setState({sayAgainSettings: payload as SayAgainSettings});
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
