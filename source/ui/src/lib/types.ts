// The protocol types. They match VSCSExtension.Core (RemoteHub and the records it sends), in camelCase.

export type LineType = "hotline" | "coldline" | "monitorIn" | "monitorOut";

export type LineState = "idle" | "incoming" | "outgoing" | "connected";

export type LineKey = {
    provider: string;
    id: string;
};

/** The kind of position at the other end of a line: en route (CTR, FSS, RDO), terminal (APP, DEP, FMP), aerodrome
 * (TWR, GND, DEL, RMP) or an ATIS. */
export type Facility = "unknown" | "enroute" | "terminal" | "aerodrome" | "atis";

export type CoordinationLine = {
    key: LineKey;
    label: string[];
    callsign: string | null;
    type: LineType;
    state: LineState;
    available: boolean;
    facility: Facility;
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
    /** Connected as a controller, who may transmit. False for observers. */
    canTransmit: boolean;
};

export type StateSnapshot = {
    session: SessionInfo;
    lines: CoordinationLine[];
    tabs: DirectAccessTab[];
    stations: RadioStation[];
    transmitting: boolean;
    crossCoupled: boolean;
    calls: CallRecord[];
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
    | "window_set_always_on_top"
    | "window_get_always_on_top"
    | "remote_access_get"
    | "remote_access_enable"
    | "remote_access_disable"
    | "audio_get_volumes"
    | "audio_set_volume"
    | "audio_get_devices"
    | "audio_set_device"
    | "audio_set_realistic_hf"
    | "audio_meter_start"
    | "audio_meter_stop"
    | "calls_clear";

export type EventPayloads = {
    session: SessionInfo;
    "coordination:lines": CoordinationLine[];
    "coordination:tabs": DirectAccessTab[];
    "radio:stations": RadioStation[];
    "radio:transmitting": boolean;
    "radio:cross_coupled": boolean;
    "window:fullscreen": boolean;
    "window:always_on_top": boolean;
    "calls:history": CallRecord[];
    "audio:input_level": number;
    "audio:volumes": AudioVolumes;
    "audio:devices": AudioDevices;
    remote_access: RemoteAccessInfo;
};

export type EventName = keyof EventPayloads;

export const sameLine = (a: LineKey, b: LineKey) => a.provider === b.provider && a.id === b.id;

/** Whether other devices can open the UI, and the addresses (with the access key) they open it at. */
export type RemoteAccessInfo = {
    enabled: boolean;
    urls: string[];
};

/** Every volume, as a slider's position from 0 (the bottom) to 1 (the top). */
export type AudioVolumes = {
    radio: number;
    microphone: number;
    coordination: number;
    tones: number;
    alerts: number;
};

export type VolumeKind = keyof AudioVolumes;

export type AudioDeviceInfo = {id: string; name: string};

/** The devices to choose from, and the IDs of those chosen. */
export type AudioDevices = {
    inputs: AudioDeviceInfo[];
    outputs: AudioDeviceInfo[];
    input?: string | null;
    output?: string | null;
    /** The output that is also a speaker (vatSys's additional device), if any. */
    speaker?: string | null;
    realisticHf: boolean;
    /** Connected to the voice server: the speaker cannot be added or removed, nor realistic HF changed. */
    locked: boolean;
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
    /** Its frequency in Hz, if it is known. */
    frequency: number | null;
    /** Where it comes from: the controller's own position, AFV's stations in range, or the profile's other sectors. */
    source: "ownPosition" | "inRange" | "profile";
};

/** A call in the history, as the telephone page's call list shows it. */
export type CallRecord = {
    id: number;
    line: LineKey;
    /** The position at the other end, as its key shows it. */
    name: string;
    callsign: string | null;
    direction: "incoming" | "outgoing";
    /** When the call started, as an ISO 8601 time. */
    time: string;
    /** The voice path opened. */
    answered: boolean;
    /** The call is over. */
    ended: boolean;
};
