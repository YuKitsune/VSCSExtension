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
