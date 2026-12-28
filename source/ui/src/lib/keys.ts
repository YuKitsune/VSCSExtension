import type {ButtonColor, ButtonHighlightColor} from "../components/Button.tsx";
import {useBlink} from "./blink.ts";
import {lineColors} from "./call-state-colors.ts";
import {matchesFilter} from "./filters.ts";
import {pressAtisMonitor, pressLine, useVscsStore} from "./store.ts";
import type {DirectAccessKey, DirectAccessTab} from "./direct-access.ts";
import type {AtisMonitor, CoordinationLine, LineColours, LineType} from "./types.ts";
import {sameLine} from "./types.ts";
import {VSCS_COLOURS} from "./vscs-colours.ts";

/**
 * A key, as what it is bound to has it look and act. A key is generic: it is bound to a coordination line, an ATIS
 * monitor, or anything else, and the binding gives it its label, its colours and what pressing it does.
 */
export type KeyBinding = {
    /** Unique among the keys shown, and stable while the key is. */
    id: string;
    /** The key's label, a row each. */
    label: string[];
    /** A smaller line under the label, if any. */
    caption?: string;
    color: ButtonColor;
    /** Any colour (#rrggbb) in place of color, such as the vatSys profile's. */
    customColor?: string;
    /** Any colour (#rrggbb) for the key's inside, framed by its own colour, as highlight does. */
    customHighlight?: string;
    highlight?: ButtonHighlightColor;
    /** It cannot be pressed now, and shows as unavailable. */
    disabled?: boolean;
    /** A ghost shows in its top-right corner: it stands in for something that is not there itself. */
    hasGhost?: boolean;
    press: () => void;
};

/** What the bindings look at besides what they are bound to: whether flashing colours are on now (blinking), and the profile's. */
export type BindingContext = {blinking: boolean; lineColours: LineColours};

export function useBindingContext(): BindingContext {
    const blinking = useBlink();
    const lineColours = useVscsStore(state => state.lineColours);
    return {blinking, lineColours};
}

// Hotlines and coldlines show which they are by their colour, so only monitor lines have a caption
const LINE_CAPTIONS: Record<LineType, string | undefined> = {
    hotline: undefined,
    coldline: undefined,
    monitorIn: "MON IN",
    monitorOut: "MON OUT",
};

/**
 * A key bound to a coordination line, like a VACS direct access key: in the line's call state colours; pressing it calls
 * an idle line, answers an incoming call, and ends an outgoing or connected call.
 */
export function bindLine(line: CoordinationLine, {blinking, lineColours}: BindingContext): KeyBinding {
    const {color, highlight, custom, customHighlight} = lineColors(line, blinking, lineColours);
    return {
        id: `line/${line.key.provider}/${line.key.id}`,
        label: line.label,
        caption: LINE_CAPTIONS[line.type],
        color,
        customColor: custom,
        customHighlight,
        highlight,
        disabled: !line.available && line.state === "idle",
        // A sector line: to a sector whose own position is offline, through the controller who has it
        hasGhost: line.isSectorLine,
        press: () => void pressLine(line),
    };
}

/**
 * A key bound to an ATIS monitor: the aerodrome, grey, and green while the monitor receives its ATIS (the frequency
 * green, as a frequency with RX on and the ATIS filter's tab have). Pressing it
 * listens to the ATIS, or stops listening to the one received.
 */
export function bindAtisMonitor(monitor: AtisMonitor): KeyBinding {
    return {
        id: `atis/${monitor.callsign}`,
        label: [monitor.aerodrome],
        color: "gray",
        customColor: monitor.isReceiving ? VSCS_COLOURS.activeFrequency : undefined,
        press: () => void pressAtisMonitor(monitor),
    };
}

/** The chosen direct access tab: the active one, or else the first. */
export function useActiveTab(): DirectAccessTab | undefined {
    return useVscsStore(state => state.tabs.find(t => t.id === state.activeTab) ?? state.tabs[0]);
}

/** The keys a key page shows, and the grid they are laid out in until the page is measured. */
export type PageKeys = {
    keys: KeyBinding[];
    /** There are no keys under any filter: no tab, and no ATIS monitor. */
    none: boolean;
    /** Changes with the tab and the filter, so the page goes back to its first page of keys. */
    id: string;
    rows: number | undefined;
    columns: number | undefined;
};

/**
 * The keys on the chosen tab, in its order (down each column of its grid, then across), and under a filter only the
 * matching ones. Under the ATIS filter, a key for each ATIS monitor follows: those are on no tab.
 */
export function usePageKeys(): PageKeys {
    const tab = useActiveTab();
    const lines = useVscsStore(state => state.lines);
    const atisMonitors = useVscsStore(state => state.atisMonitors);
    const filter = useVscsStore(state => state.filter);
    const context = useBindingContext();

    const onTab = (tab?.keys ?? [])
        .map(key => ({key, line: lines.find(l => sameLine(l.key, key.line))}))
        .filter((k): k is {key: DirectAccessKey; line: CoordinationLine} => k.line !== undefined)
        .filter(k => matchesFilter(k.line, filter))
        .sort((a, b) => a.key.column - b.key.column || a.key.row - b.key.row)
        .map(k => bindLine(k.line, context));
    const monitors = filter === "atis" ? atisMonitors.map(bindAtisMonitor) : [];

    return {
        keys: [...onTab, ...monitors],
        none: tab === undefined && atisMonitors.length === 0,
        id: `${tab?.id ?? ""}/${filter}`,
        rows: tab?.rows,
        columns: tab?.columns,
    };
}
