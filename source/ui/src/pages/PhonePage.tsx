import {clsx} from "clsx";
import {useBlink} from "../lib/blink.ts";
import {lineColors} from "../lib/call-state-colors.ts";
import {pressLine, useVscsStore} from "../lib/store.ts";
import {type CoordinationLine, type DirectAccessTab, type LineType, sameLine} from "../lib/types.ts";
import Button from "../components/Button.tsx";
import ButtonLabel from "../components/ButtonLabel.tsx";

/** The width of a direct access key: narrower beside the frequencies, as in the vacs client's split view. */
export const keyWidth = (split: boolean) => (split ? "5.5rem" : "6.25rem");

/** The gap between keys, and around them. */
export const keyGap = (split: boolean) => (split ? "0.375rem" : "0.5rem");

/** The width the keys of a tab take, with their gaps, so the split page can make room for them. */
export const tabWidth = (columns: number, split: boolean) =>
    `calc(${keyWidth(split)} * ${columns} + ${keyGap(split)} * ${columns + 1})`;

/** The chosen tab: the active one, or else the first. */
export function useActiveTab(): DirectAccessTab | undefined {
    return useVscsStore(state => state.tabs.find(t => t.id === state.activeTab) ?? state.tabs[0]);
}

/**
 * The direct access keys of the chosen tab, as on a VACS direct access page, each at its cell of the tab's grid. Cells
 * without a key are left empty.
 */
function PhonePage({split = false}: {split?: boolean}) {
    const tab = useActiveTab();
    const lines = useVscsStore(state => state.lines);
    const linked = useVscsStore(state => state.linked);

    if (tab === undefined) {
        return (
            <div className="w-full h-full p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                <p>{linked ? "No coordination lines. Your vatSys profile and sector set the lines." : "Connecting to vatSys..."}</p>
            </div>
        );
    }

    const gap = keyGap(split);

    return (
        <div className="w-full h-full overflow-auto scrollbar-none">
            <div
                className="w-min h-full grid"
                style={{
                    gridTemplateRows: `repeat(${tab.rows}, minmax(0, 1fr))`,
                    gridTemplateColumns: `repeat(${tab.columns}, ${keyWidth(split)})`,
                    gap,
                    padding: `0.75rem ${gap}`,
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
