import type {AtisMonitor} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type AtisState = {
    /** Every ATIS the controller can listen to: their own first, then the others within visibility range. */
    atisMonitors: AtisMonitor[];
};

export const atisUnlinked: AtisState = {
    atisMonitors: [],
};

export const atisEvents: EventHandlers<AtisState> = {
    "atis:monitors": payload => ({atisMonitors: payload as AtisMonitor[]}),
};
