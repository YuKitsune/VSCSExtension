import type {CoordinationLine, Facility} from "./types.ts";

/** A direct access filter: every key, or only the keys of one kind of position. */
export type Filter = "all" | Exclude<Facility, "unknown">;

/** The filter tabs down the right of the keys, from the top. */
export const FILTERS: {id: Filter; label: string}[] = [
    {id: "all", label: "ALL"},
    {id: "enroute", label: "ENR"},
    {id: "terminal", label: "TCU"},
    {id: "aerodrome", label: "AD"},
    {id: "atis", label: "ATIS"},
];

/** Whether a line's key shows under the filter. */
export const matchesFilter = (line: CoordinationLine, filter: Filter) => filter === "all" || line.facility === filter;
