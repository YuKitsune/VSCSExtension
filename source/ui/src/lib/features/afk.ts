import type {AfkState} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type AfkFeatureState = {
    /** AFK (away from keyboard) is on. */
    afk: AfkState;
};

export const afkUnlinked: AfkFeatureState = {
    afk: {on: false, periods: []},
};

export const afkEvents: EventHandlers<AfkFeatureState> = {
    afk: payload => ({afk: payload as AfkState}),
};
