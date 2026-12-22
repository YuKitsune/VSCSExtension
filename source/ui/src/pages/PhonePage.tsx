import {clsx} from "clsx";
import {type RefObject, useEffect, useRef, useState} from "react";
import {useBlink} from "../lib/blink.ts";
import {type Filter, matchesFilter} from "../lib/filters.ts";
import {lineColors} from "../lib/call-state-colors.ts";
import {pressLine, useVscsStore} from "../lib/store.ts";
import {
    type CoordinationLine,
    type DirectAccessKey,
    type DirectAccessTab,
    type LineType,
    isAtisMonitor,
    sameLine,
} from "../lib/types.ts";
import Button from "../components/Button.tsx";
import ButtonLabel from "../components/ButtonLabel.tsx";

/** The gap between keys, and around them, in rem: as in the vacs client's split view, beside the frequencies. */
const KEY_GAP_REM = 0.375;

/** The space above and below the keys, in rem: as around the frequency objects (RadioPage's p-1.5). */
const PADDING_Y_REM = 0.375;

/** The size of a key, in rem: square, and the same whatever the window's size, as the vacs client's split view. */
const KEY_REM = 5.5;

/** The grid until the panel is measured, when there is no tab (only ATISes): VatSysPagesLayout's. */
const DEFAULT_ROWS = 6;
const DEFAULT_COLUMNS = 5;

/** The chosen tab: the active one, or else the first. */
export function useActiveTab(): DirectAccessTab | undefined {
    return useVscsStore(state => state.tabs.find(t => t.id === state.activeTab) ?? state.tabs[0]);
}

/**
 * The direct access keys of the chosen tab, as on a VACS direct access page. The keys are squares of a fixed size, in
 * the tab's order (down each column of its grid, then across), and fill the panel down each column and then on into the
 * next, as many rows and columns as fit. Under a filter, only the matching keys show. When they do not all fit, the
 * bottom-right cell is a key to the next page of them, on every page.
 *
 * The ATISes' keys are on no tab, and show only under the ATIS filter: all of them, after the tab's own ATIS keys.
 */
function PhonePage() {
    const tab = useActiveTab();
    const lines = useVscsStore(state => state.lines);
    const filter = useVscsStore(state => state.filter);
    const linked = useVscsStore(state => state.linked);
    const ref = useRef<HTMLDivElement>(null);
    const {width, height} = useSize(ref);
    // The page of keys shown, for this tab and filter: back to the first when either changes
    const [page, setPage] = useState({of: "", index: 0});

    const keys = shownKeys(tab, lines, filter);

    if (tab === undefined && keys.length === 0) {
        return (
            <div className="w-full h-full p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                <p>
                    {linked
                        ? "No coordination lines."
                        : "Connecting to vatSys..."}
                </p>
            </div>
        );
    }

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const size = KEY_REM * rem;
    const gap = KEY_GAP_REM * rem;
    // Until the panel is measured, the tab's own grid
    const rows =
        height > 0
            ? Math.max(1, Math.floor((height - 2 * PADDING_Y_REM * rem + gap) / (size + gap)))
            : (tab?.rows ?? DEFAULT_ROWS);
    const columns =
        width > 0 ? Math.max(1, Math.floor((width - gap) / (size + gap))) : (tab?.columns ?? DEFAULT_COLUMNS);

    const cells = rows * columns;
    const perPage = keys.length > cells ? Math.max(1, cells - 1) : cells;
    const pages = Math.max(1, Math.ceil(keys.length / perPage));
    const of = `${tab?.id ?? ""}/${filter}`;
    const index = page.of === of ? page.index % pages : 0;
    const shown = keys.slice(index * perPage, (index + 1) * perPage);

    const cell = (n: number) => ({gridRow: (n % rows) + 1, gridColumn: Math.floor(n / rows) + 1});

    return (
        <div className="relative w-full h-full">
            {/* Fills the panel, whatever the keys, to measure it by */}
            <div ref={ref} className="absolute inset-0 pointer-events-none" />
            <div className="absolute inset-0 overflow-hidden">
                <div
                    className="w-min grid"
                    style={{
                        gridTemplateRows: `repeat(${rows}, ${size}px)`,
                        gridTemplateColumns: `repeat(${columns}, ${size}px)`,
                        gap: `${gap}px`,
                        padding: `${PADDING_Y_REM}rem ${gap}px`,
                    }}
                >
                    {shown.map((line, n) => (
                        <div key={`${line.key.provider}/${line.key.id}`} className="min-h-0" style={cell(n)}>
                            <LineKey line={line} />
                        </div>
                    ))}
                    {pages > 1 && (
                        <div className="min-h-0" style={cell(cells - 1)}>
                            <Button
                                color="gray"
                                className="w-full h-full text-sm"
                                title="The next page of keys"
                                onClick={() => setPage({of, index: (index + 1) % pages})}
                            >
                                <p className="leading-5">
                                    NEXT
                                    <br />
                                    {index + 1}/{pages}
                                </p>
                            </Button>
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
}

// The lines whose keys show, in the tab's order: down each column of its grid, then across. Under a filter, only the
// matching ones. Under the ATIS filter, every ATIS's key follows, as those are on no tab.
function shownKeys(tab: DirectAccessTab | undefined, lines: CoordinationLine[], filter: Filter): CoordinationLine[] {
    const onTab = (tab?.keys ?? [])
        .map(key => ({key, line: lines.find(l => sameLine(l.key, key.line))}))
        .filter((k): k is {key: DirectAccessKey; line: CoordinationLine} => k.line !== undefined)
        .filter(k => matchesFilter(k.line, filter))
        .sort((a, b) => a.key.column - b.key.column || a.key.row - b.key.row)
        .map(k => k.line);
    const atises = filter === "atis" ? lines.filter(isAtisMonitor) : [];
    return [...onTab, ...atises];
}

// The element's size, following it as the window or the zoom changes. 0 until it has been measured. The element only
// exists once there is a tab, so this looks again after each render.
function useSize(ref: RefObject<HTMLElement | null>) {
    const [width, setWidth] = useState(0);
    const [height, setHeight] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => {
            setWidth(entries[0].contentRect.width);
            setHeight(entries[0].contentRect.height);
        });
        observer.observe(element);
        return () => observer.disconnect();
    });

    return {width, height};
}

// Hotlines and coldlines show which they are by their colour, and ATISes by the filter they are under, so only monitor
// lines are labelled
const TYPE_LABELS: Record<LineType, string | undefined> = {
    hotline: undefined,
    coldline: undefined,
    monitorIn: "MON IN",
    monitorOut: "MON OUT",
    atisMonitor: undefined,
};

export function LineKey({line}: {line: CoordinationLine}) {
    const blink = useBlink();
    const lineColours = useVscsStore(state => state.lineColours);
    const {color, highlight, custom} = lineColors(line, blink, lineColours);
    const unavailable = !line.available && line.state === "idle";

    return (
        <Button
            color={color}
            customColor={custom}
            highlight={highlight}
            disabled={unavailable}
            className={clsx(
                "h-full w-full rounded leading-[1.125rem]",
                color === "gray" ? "p-1.5" : "p-[calc(0.375rem+1px)]",
                unavailable && "text-gray-500",
            )}
            title={line.callsign ?? undefined}
            onClick={() => void pressLine(line)}
        >
            <ButtonLabel label={line.label} />
            {TYPE_LABELS[line.type] !== undefined && <p className="text-xs font-normal">{TYPE_LABELS[line.type]}</p>}
        </Button>
    );
}

export default PhonePage;
