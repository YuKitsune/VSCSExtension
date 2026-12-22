import type {RadioStation} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type RadioState = {
    stations: RadioStation[];
    transmitting: boolean;
    /** The ID of the frequency the last transmission was received on, if any since the UI linked. */
    lastReceived: string | undefined;
};

export const radioUnlinked: RadioState = {
    stations: [],
    transmitting: false,
    lastReceived: undefined,
};

export const radioEvents: EventHandlers<RadioState> = {
    "radio:stations": (payload, state) => {
        const stations = payload as RadioStation[];
        // A frequency that has started receiving is where the last transmission was received
        const started = stations.find(s => s.receiving && !state.stations.some(old => old.id === s.id && old.receiving));
        return {stations, lastReceived: started?.id ?? state.lastReceived};
    },
    "radio:transmitting": payload => ({transmitting: payload as boolean}),
};

/** vatSys takes this many of the controller's own frequencies at most. Guard and Unicom do not count. */
export const MAX_FREQUENCIES = 8;

/** The controller's own frequencies: not Guard or Unicom. */
export const ownStations = (stations: RadioStation[]) => stations.filter(s => !s.special);

/** Guard and Unicom, once added, Guard first. */
export const specialStations = (stations: RadioStation[]) =>
    stations.filter(s => !!s.special).sort((a, b) => (a.special === "guard" ? -1 : b.special === "guard" ? 1 : 0));

/** Whether vatSys takes another of the controller's own frequencies. Guard and Unicom do not count. */
export const canAddOwnFrequency = (stations: RadioStation[]) => ownStations(stations).length < MAX_FREQUENCIES;

/** Whether anything can be added: another of the controller's own frequencies, or Guard or Unicom. */
export const canAddFrequency = (stations: RadioStation[]) =>
    canAddOwnFrequency(stations) || specialStations(stations).length < 2;
