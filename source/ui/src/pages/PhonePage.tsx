import {clsx} from "clsx";
import {type RefObject, useEffect, useRef, useState} from "react";
import {useBlink} from "../lib/blink.ts";
import {lineColors} from "../lib/call-state-colors.ts";
import {pressLine, useVscsStore} from "../lib/store.ts";
import {type CoordinationLine, type DirectAccessTab, type LineType, sameLine} from "../lib/types.ts";
import Button from "../components/Button.tsx";
import ButtonLabel from "../components/ButtonLabel.tsx";

/** The gap between keys, and around them (in rem): narrower beside the frequencies, as in the vacs client's split view. */
const keyGap = (split: boolean) => (split ? 0.375 : 0.5);

/** The space above and below the keys, in rem. */
const PADDING_Y_REM = 0.75;

/** The size of a key until the page has been measured, in rem. */
const FALLBACK_KEY_REM = 5.5;

/** The chosen tab: the active one, or else the first. */
export function useActiveTab(): DirectAccessTab | undefined {
    return useVscsStore(state => state.tabs.find(t => t.id === state.activeTab) ?? state.tabs[0]);
}

/**
 * The direct access keys of the chosen tab, as on a VACS direct access page, each at its cell of the tab's grid. Cells
 * without a key are left empty. The keys are square: the rows share the page's height, and each key is as wide as it
 * is high.
 */
function PhonePage({split = false}: {split?: boolean}) {
    const tab = useActiveTab();
    const lines = useVscsStore(state => state.lines);
    const linked = useVscsStore(state => state.linked);
    const ref = useRef<HTMLDivElement>(null);
    const height = useHeight(ref);

    if (tab === undefined) {
        return (
            <div className="w-full h-full p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                <p>{linked ? "No coordination lines. Your vatSys profile and sector set the lines." : "Connecting to vatSys..."}</p>
            </div>
        );
    }

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const gap = keyGap(split) * rem;
    const fitted = (height - 2 * PADDING_Y_REM * rem - gap * (tab.rows - 1)) / tab.rows;
    const size = height > 0 ? Math.max(Math.floor(fitted), 24) : FALLBACK_KEY_REM * rem;

    return (
        <div ref={ref} className="w-full h-full overflow-auto scrollbar-none">
            <div
                className="w-min grid"
                style={{
                    gridTemplateRows: `repeat(${tab.rows}, ${size}px)`,
                    gridTemplateColumns: `repeat(${tab.columns}, ${size}px)`,
                    gap: `${gap}px`,
                    padding: `${PADDING_Y_REM}rem ${gap}px`,
                }}
            >
                {tab.keys.map(key => {
                    const line = lines.find(l => sameLine(l.key, key.line));
                    return (
                        line !== undefined && (
                            <div
                                key={`${key.line.provider}/${key.line.id}`}
                                className="min-h-0"
                                style={{gridRow: key.row + 1, gridColumn: key.column + 1}}
                            >
                                <LineKey line={line} />
                            </div>
                        )
                    );
                })}
            </div>
        </div>
    );
}

// The element's height, following it as the window or the zoom changes. 0 until it has been measured. The element
// only exists once there is a tab, so this looks again after each render.
function useHeight(ref: RefObject<HTMLElement | null>) {
    const [height, setHeight] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    });

    return height;
}

// Hotlines and coldlines show which they are by their colour, so only monitor lines are labelled
const TYPE_LABELS: Record<LineType, string | undefined> = {
    hotline: undefined,
    coldline: undefined,
    monitorIn: "MON IN",
    monitorOut: "MON OUT",
};

function LineKey({line}: {line: CoordinationLine}) {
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
