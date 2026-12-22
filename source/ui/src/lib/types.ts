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

/** Guard (121.500) and Unicom (122.800): offered under Other when adding a frequency. */
export type SpecialFrequency = "guard" | "unicom";

export type RadioStation = {
    id: string;
    name: string;
    /** In Hz. */
    frequency: number;
    receive: boolean;
    transmit: boolean;
    receiving: boolean;
    receivingCallsigns: string[];
    /** Guard or Unicom; null (or missing, from an older extension) for one of the controller's own frequencies. */
    special?: SpecialFrequency | null;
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
    /** The controller's position ID ("SAN"), if their position has one. */
    positionId: string | null;
};

/**
 * A voice ATIS the controller can listen to through the ATIS monitor. Listening to an ATIS is neither a call nor a
 * transmission.
 */
export type AtisMonitor = {
    callsign: string;
    /** Its aerodrome, as YMML. */
    aerodrome: string;
    /** The ATIS monitor receives it, so the controller hears it. One ATIS at most. */
    isReceiving: boolean;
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
    audioKeys: AudioKeys;
    calls: CallRecord[];
    playback: PlaybackSnapshot;
    afk: AfkState;
    alerts: AlertsSnapshot;
    effects: EffectsSettings;
    atisMonitors: AtisMonitor[];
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
    | "radio_hold_tx"
    | "audio_set_mute_input"
    | "audio_set_speaker_tones"
    | "window_zoom"
    | "window_get_zoom"
    | "window_set_fullscreen"
    | "window_get_fullscreen"
    | "window_set_mini"
    | "window_get_mini"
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
    | "alerts_set_settings"
    | "atis_listen"
    | "atis_stop_listening";

export type EventPayloads = {
    session: SessionInfo;
    "radar:selected_pilot": SelectedPilot | null;
    "coordination:lines": CoordinationLine[];
    "coordination:tabs": DirectAccessTab[];
    "radio:stations": RadioStation[];
    "radio:transmitting": boolean;
    "window:fullscreen": boolean;
    "window:always_on_top": boolean;
    "window:mini": boolean;
    "calls:history": CallRecord[];
    "audio:input_level": number;
    "audio:volumes": AudioVolumes;
    "audio:keys": AudioKeys;
    "audio:devices": AudioDevices;
    "audio:effects": EffectsSettings;
    remote_access: RemoteAccessInfo;
    "playback:state": PlaybackState;
    "playback:recordings": Recording[];
    "playback:settings": PlaybackSettings;
    afk: AfkState;
    "alerts:blocked": BlockedState;
    "alerts:settings": AlertSettings;
    "atis:monitors": AtisMonitor[];
};

export type EventName = keyof EventPayloads;

export const sameLine = (a: LineKey, b: LineKey) => a.provider === b.provider && a.id === b.id;

/** Whether other devices can open the UI, and the addresses (with the access key) they open it at. */
export type RemoteAccessInfo = {
    enabled: boolean;
    urls: string[];
};

/** The function row's audio keys: the microphone muted, and the VSCS's tones also on the speaker. */
export type AudioKeys = {
    muteInput: boolean;
    speakerTones: boolean;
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
    /** Where it comes from: the controller's own position, the profile's other sectors, or other (Guard and Unicom). */
    source: "ownPosition" | "profile" | "other";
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

/** A transmission received on a frequency, the controller's own transmission, or a line call (hotline or coldline). */
export type RecordingDirection = "rx" | "tx" | "coord";

/** A station heard, or the controller, on a frequency. */
export type FrequencyParticipant = {
    kind: "frequency";
    /** Null when nobody's was caught. */
    callsign: string | null;
    /** For a controller with one, their position ID ("SAN"). */
    positionId: string | null;
    frequencyHz: number;
};

/** A controller on a line call, by position ID ("SAN"), or by callsign if they have none. */
export type CallParticipant = {kind: "call"; positionId: string};

export type Participant = FrequencyParticipant | CallParticipant;

/** One recording in the PLAY BACK list: a transmission or a line call. The audio stays in the extension. */
export type Recording = {
    id: number;
    direction: RecordingDirection;
    /** For a line call: "Hotline" or "Coldline", if known. */
    line: string | null;
    startUtc: string;
    endUtc: string;
    /** 0 for a line call where nobody spoke. */
    durationSeconds: number;
    /**
     * Who was on it. For a transmission, who transmitted and on which frequency; the controller's own transmission has
     * one for each frequency it went out on. On a line call, who the line was with.
     */
    participants: Participant[];
    /** Other stations blocked each other: more than one transmitted at once. */
    blocked: boolean;
    /** It was received while the controller was transmitting: they blocked each other. */
    blockedWhileTransmitting: boolean;
    /** A line call where nobody spoke: listed, with nothing to play. */
    silent: boolean;
};

/** One time away: when AFK was turned on, and off (null while it is still on). */
export type AfkPeriod = {startUtc: string; endUtc: string | null};

export type AfkState = {
    on: boolean;
    /** The recent times away, oldest first. PLAY BACK marks them in its list. */
    periods: AfkPeriod[];
};

/** The recording being replayed. */
export type NowPlaying = {
    /** The recording, as the PLAY BACK list has it. */
    recording: Recording;
    paused: boolean;
    continuous: boolean;
    positionSeconds: number;
    lengthSeconds: number;
};

export type PlaybackState = {
    /** Recording works with this vatSys. If not, disabledReason says why. */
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
    stopOnNewAudio: boolean;
    highlightSelectedPilot: boolean;
    /** 0-200. */
    volumePercent: number;
    /** 100-200. */
    speedPercent: number;
};

export type PlaybackSnapshot = {
    state: PlaybackState;
    recordings: Recording[];
    settings: PlaybackSettings;
};

// The alerts (VSCSExtension.Core/Alerts/AlertService.cs and AlertSettings.cs)

/** Who blocked the controller, while the SAY AGAIN key shows BLOCKED; and the frequencies being blocked
 * the controller right now (in Hz), which flash red. */
export type BlockedState = {
    transmission: {callsign: string; where: string} | null;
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
    /** A faint mains hum in the controller's frequency transmissions. */
    mainsNoise: boolean;
};

/** mediaResumeSeconds for "never resume". */
export const RESUME_NEVER = 6;
