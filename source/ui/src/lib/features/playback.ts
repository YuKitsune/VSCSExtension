import type {PlaybackSettings, PlaybackState, Recording} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type PlaybackFeatureState = {
    /** Recording and replay, for the SAY AGAIN key and PLAY BACK. Undefined until the state has loaded. */
    playback: PlaybackState | undefined;
    /** The PLAY BACK list, newest first. */
    playbackRecordings: Recording[];
    playbackSettings: PlaybackSettings | undefined;
};

export const playbackUnlinked: PlaybackFeatureState = {
    playback: undefined,
    playbackRecordings: [],
    playbackSettings: undefined,
};

export const playbackEvents: EventHandlers<PlaybackFeatureState> = {
    "playback:state": payload => ({playback: payload as PlaybackState}),
    "playback:recordings": payload => ({playbackRecordings: payload as Recording[]}),
    "playback:settings": payload => ({playbackSettings: payload as PlaybackSettings}),
};
