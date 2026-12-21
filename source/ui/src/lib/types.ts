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

/** The pilot selected on the radar. PLAY BACK highlights their calls. */
export type SelectedPilot = {callsign: string; name: string | null};

export type StateSnapshot = {
    session: SessionInfo;
    selectedPilot: SelectedPilot | null;
    lines: CoordinationLine[];
    tabs: DirectAccessTab[];
    stations: RadioStation[];
    transmitting: boolean;
    crossCoupled: boolean;
    calls: CallRecord[];
    playback: PlaybackSnapshot;
    afk: boolean;
    alerts: AlertsSnapshot;
    effects: EffectsSettings;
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
    | "audio_set_effects"
    | "calls_clear"
    | "playback_play"
    | "playback_play_latest"
    | "playback_pause"
    | "playback_resume"
    | "playback_stop"
    | "playback_delete_all"
    | "playback_set_settings"
    | "afk_set"
    | "alerts_set_settings";

export type EventPayloads = {
    session: SessionInfo;
    "radar:selected_pilot": SelectedPilot | null;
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
    "audio:effects": EffectsSettings;
    remote_access: RemoteAccessInfo;
    "playback:state": PlaybackState;
    "playback:calls": PlaybackRow[];
    "playback:settings": PlaybackSettings;
    afk: boolean;
    "alerts:blocked": BlockedState;
    "alerts:settings": AlertSettings;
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

// Recording and replay (VSCSExtension.Core/Playback/PlaybackState.cs and PlaybackSettings.cs). Times are UTC, as ISO
// strings.

/** Received on a frequency, the controller's own transmission, or a hotline or coldline call. */
export type CallDirection = "rx" | "tx" | "coord";

/** One recorded call in the PLAY BACK list. The audio stays in the extension. */
export type RecordedCall = {
    id: number;
    direction: CallDirection;
    /** For a line call: "Hotline" or "Coldline", if known. */
    line: string | null;
    startUtc: string;
    endUtc: string;
    /** 0 for a line call where nobody spoke. */
    durationSeconds: number;
    /** Who called; for a line call, who the line was with. */
    callsigns: string[];
    /** In Hz; 0 for a line call. */
    frequencyHz: number;
    /** Other stations blocked each other: more than one transmitted at once. */
    blocked: boolean;
    /** It came in while the controller was transmitting: they blocked each other. */
    blockedWhileTransmitting: boolean;
    /** A line call where nobody spoke: listed, with nothing to play. */
    silent: boolean;
};

/** A call, or an AFK marker ("Away from Keyboard 0402Z", "Back at Keyboard 0431Z"). */
export type PlaybackRow =
    | {kind: "call"; call: RecordedCall; atUtc: null}
    | {kind: "away" | "back"; call: null; atUtc: string};

/** The call being replayed. */
export type NowPlaying = {
    callId: number;
    /** "QFA123", "You", or a line call's controllers. */
    who: string;
    /** "118.500", or "Hotline" / "Coldline" / "Coord". */
    where: string;
    paused: boolean;
    continuous: boolean;
    positionSeconds: number;
    lengthSeconds: number;
};

export type PlaybackState = {
    /** Calls are recorded with this vatSys. If not, disabledReason says why. */
    available: boolean;
    disabledReason: string | null;
    playing: NowPlaying | null;
};

export type PlaybackSettings = {
    /** The keybinds, set in vatSys's Keyboard window. Changes from the UI are ignored. */
    replayBinding: string;
    coordReplayBinding: string;
    /** 1-5. */
    retentionMinutes: number;
    /** 1-10. */
    coordRetentionMinutes: number;
    stopOnNewCall: boolean;
    highlightSelectedPilot: boolean;
    /** 0-200. */
    volumePercent: number;
    /** 100-200. */
    speedPercent: number;
};

export type PlaybackSnapshot = {
    state: PlaybackState;
    calls: PlaybackRow[];
    settings: PlaybackSettings;
};

// The alerts (VSCSExtension.Core/Alerts/AlertService.cs and AlertSettings.cs)

/** Who blocked the controller, while the SAY AGAIN key shows BLOCKED; and the frequencies being blocked
 * the controller right now (in Hz), which flash red. */
export type BlockedState = {
    call: {callsign: string; where: string} | null;
    frequencies: number[];
};

/** When the Blocked tone plays: never, as soon as a station blocks the controller, or at PTT release. */
export type BlockedTone = "off" | "during" | "after";

export type AlertSettings = {
    handoffAlert: boolean;
    /** 3-10, or REPEAT_OFF. */
    handoffRepeatSeconds: number;
    /** BLOCKED on the SAY AGAIN key, and the frequency flashing red. */
    showBlocked: boolean;
    blockedTone: BlockedTone;
};

/** handoffRepeatSeconds for "don't repeat". */
export const REPEAT_OFF = 2;

export type AlertsSnapshot = {
    blocked: BlockedState;
    settings: AlertSettings;
};

// The media effects (VSCSExtension.Core/Audio/EffectsSettings.cs)

export type EffectsSettings = {
    pauseMedia: boolean;
    /** 1-5, or RESUME_NEVER. */
    mediaResumeSeconds: number;
    duckDiscord: boolean;
    /** 10-100, in tens. */
    duckPercent: number;
};

/** mediaResumeSeconds for "never resume". */
export const RESUME_NEVER = 6;
