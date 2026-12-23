import {directAccessTabs, type DirectAccessTab} from "../direct-access.ts";
import type {CallRecord, CoordinationLine, LineColours} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type CoordinationState = {
    lines: CoordinationLine[];
    /** The direct access tabs the lines make, with their keys at their cells. */
    tabs: DirectAccessTab[];
    /** The ID of the chosen tab. The first tab, if it is not there. */
    activeTab: string | undefined;
    /** The calls of this session, newest first. */
    calls: CallRecord[];
    /** The line keys' colours, from the vatSys profile. */
    lineColours: LineColours;
};

/** The colours of vatSys's own profile, until the extension sends the profile's (or if it has none). */
export const DEFAULT_LINE_COLOURS: LineColours = {
    hotline: "#ebeb00",
    openHotline: "#00eb00",
    coldline: "#00ebeb",
    openColdline: "#5b447a",
};

export const coordinationUnlinked: CoordinationState = {
    lines: [],
    tabs: [],
    activeTab: undefined,
    calls: [],
    lineColours: DEFAULT_LINE_COLOURS,
};

export const coordinationEvents: EventHandlers<CoordinationState> = {
    "coordination:lines": payload => {
        const lines = payload as CoordinationLine[];
        return {lines, tabs: directAccessTabs(lines)};
    },
    "calls:history": payload => ({calls: payload as CallRecord[]}),
};
