import {emitInputLevel} from "../input-level.ts";
import type {AudioDevices, AudioOptions, AudioVolumes, EffectsSettings} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type AudioState = {
    audioOptions: AudioOptions;
    /**
     * vatSys's volumes and audio devices, once the settings have asked for them. Every UI is told when any changes
     * them, so each settings page follows the others.
     */
    volumes: AudioVolumes | undefined;
    audioDevices: AudioDevices | undefined;
    /** The media effects' settings, once the state has loaded. */
    effectsSettings: EffectsSettings | undefined;
};

export const audioUnlinked: AudioState = {
    audioOptions: {muteInput: false, speakerTones: false, isAllAudioOnSpeaker: false},
    volumes: undefined,
    audioDevices: undefined,
    effectsSettings: undefined,
};

export const audioEvents: EventHandlers<AudioState> = {
    "audio:options": payload => ({audioOptions: payload as AudioOptions}),
    "audio:volumes": payload => ({volumes: payload as AudioVolumes}),
    "audio:devices": payload => ({audioDevices: payload as AudioDevices}),
    "audio:effects": payload => ({effectsSettings: payload as EffectsSettings}),
    // Many times a second, to the meter only: not kept in the state
    "audio:input_level": payload => {
        emitInputLevel(payload as number);
        return undefined;
    },
};
