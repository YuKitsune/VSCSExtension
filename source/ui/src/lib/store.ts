import {create} from "zustand";
import {transport} from "./transport.ts";
import type {CoordinationLine, LineColours, LineKey, RadioStation, SessionInfo} from "./types.ts";

export type Page = "phone" | "radio";

type VscsState = {
    /** The WebSocket to the extension is open and the state has loaded. */
    linked: boolean;
    session: SessionInfo;
    lines: CoordinationLine[];
    stations: RadioStation[];
    transmitting: boolean;
    page: Page;
    /** The line keys' colours, from the vatSys profile. */
    lineColours: LineColours;
    /** The window, or the browser, is full screen. */
    fullscreen: boolean;
    /** The last error from a command, shown in the info grid until the next command. */
    error: string | undefined;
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
    session: {connected: false, callsign: null},
    lines: [],
    stations: [],
    transmitting: false,
    page: "phone",
    lineColours: DEFAULT_LINE_COLOURS,
    fullscreen: false,
    error: undefined,
}));

/** The UI is in the vatSys window (?desktop), not a browser. */
export const isDesktopWindow = new URLSearchParams(window.location.search).has("desktop");

export const goToPage = (page: Page) => useVscsStore.setState({page});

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
export const answer = (key: LineKey) => run(() => transport.invoke("coordination_answer", {...key}));
export const hangUp = (key: LineKey) => run(() => transport.invoke("coordination_hangup", {...key}));
export const hangUpAll = () => run(() => transport.invoke("coordination_hangup_all"));

export const setReceive = (station: RadioStation, value: boolean) =>
    run(() => transport.invoke("radio_set_rx", {id: station.id, value}));
export const setTransmit = (station: RadioStation, value: boolean) =>
    run(() => transport.invoke("radio_set_tx", {id: station.id, value}));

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
                const snapshot = await transport.invoke<{
                    session: SessionInfo;
                    lines: CoordinationLine[];
                    stations: RadioStation[];
                    transmitting: boolean;
                    lineColours: LineColours | null;
                }>("state_get");
                useVscsStore.setState({
                    ...snapshot,
                    lineColours: snapshot.lineColours ?? DEFAULT_LINE_COLOURS,
                    linked: true,
                });
                if (isDesktopWindow) {
                    useVscsStore.setState({fullscreen: await transport.invoke<boolean>("window_get_fullscreen")});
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
                case "radio:stations":
                    useVscsStore.setState({stations: payload as RadioStation[]});
                    break;
                case "radio:transmitting":
                    useVscsStore.setState({transmitting: payload as boolean});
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
