// The protocol types. They match VSCSExtension.Core (RemoteHub and the records it sends), in camelCase.

export type LineType = "hotline" | "coldline" | "monitorIn" | "monitorOut";

export type LineState = "idle" | "incoming" | "outgoing" | "connected";

export type LineKey = {
    provider: string;
    id: string;
};

export type CoordinationLine = {
    key: LineKey;
    label: string[];
    callsign: string | null;
    type: LineType;
    state: LineState;
    available: boolean;
};

export type RadioStation = {
    id: string;
    name: string;
    /** In Hz. */
    frequency: number;
    receive: boolean;
    transmit: boolean;
    receiving: boolean;
    receivingCallsigns: string[];
};

/** A line's key on a direct access tab, at its cell (from 0 at the top left). */
export type DirectAccessKey = {
    line: LineKey;
    row: number;
    column: number;
};

/** A page of direct access keys, chosen by its tab: a grid of rows by columns, some cells holding a key. */
export type DirectAccessTab = {
    id: string;
    label: string;
    rows: number;
    columns: number;
    keys: DirectAccessKey[];
};

export type SessionInfo = {
    connected: boolean;
    callsign: string | null;
};

export type StateSnapshot = {
    session: SessionInfo;
    lines: CoordinationLine[];
    tabs: DirectAccessTab[];
    stations: RadioStation[];
    transmitting: boolean;
    crossCoupled: boolean;
};

export type Command =
    | "state_get"
    | "coordination_call"
    | "coordination_answer"
    | "coordination_hangup"
    | "coordination_hangup_all"
    | "radio_set_rx"
    | "radio_set_tx"
    | "radio_station_options"
    | "radio_add"
    | "radio_remove"
    | "radio_ptt"
    | "radio_set_cross_coupled"
    | "window_zoom"
    | "window_get_zoom"
    | "window_set_fullscreen"
    | "window_get_fullscreen"
    | "remote_access_get"
    | "remote_access_enable";

export type EventPayloads = {
    session: SessionInfo;
    "coordination:lines": CoordinationLine[];
    "coordination:tabs": DirectAccessTab[];
    "radio:stations": RadioStation[];
    "radio:transmitting": boolean;
    "radio:cross_coupled": boolean;
    "window:fullscreen": boolean;
};

export type EventName = keyof EventPayloads;

export const sameLine = (a: LineKey, b: LineKey) => a.provider === b.provider && a.id === b.id;

/** Whether other devices can open the UI, and the addresses (with the access key) they open it at. */
export type RemoteAccessInfo = {
    enabled: boolean;
    urls: string[];
};

/** The line keys' colours (#rrggbb), from the vatSys profile's Colours.xml. */
export type LineColours = {
    hotline: string;
    openHotline: string;
    coldline: string;
    openColdline: string;
};

/** A station that can be added to the VSCS. */
export type StationOption = {
    /** What is added, e.g. "SY-N_APP". */
    callsign: string;
    /** Its position ID, e.g. "SAN", if it has one. */
    positionId: string | null;
};
