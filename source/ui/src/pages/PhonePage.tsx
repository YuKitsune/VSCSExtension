import {clsx} from "clsx";
import {useBlink} from "../lib/blink.ts";
import {lineColors} from "../lib/call-state-colors.ts";
import {pressLine, useVscsStore} from "../lib/store.ts";
import type {CoordinationLine, LineType} from "../lib/types.ts";
import Button from "../components/Button.tsx";
import ButtonLabel from "../components/ButtonLabel.tsx";

const ROWS = 6;

/**
 * The direct access keys, as on a VACS direct access page: one key for each coordination line, from every provider.
 * Columns of six keys, scrolled sideways.
 */
function PhonePage() {
    const lines = useVscsStore(state => state.lines);
    const linked = useVscsStore(state => state.linked);

    if (lines.length === 0) {
        return (
            <div className="w-full h-full p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                <p>{linked ? "No coordination lines. Your vatSys profile and sector set the lines." : "Connecting to vatSys..."}</p>
            </div>
        );
    }

    return (
        <div
            className="w-full h-full overflow-x-auto overflow-y-hidden scrollbar-none"
            onWheel={e => {
                e.currentTarget.scrollLeft += e.deltaY;
            }}
        >
            <div
                className="w-min h-full py-3 grid grid-flow-col"
                style={{gridTemplateRows: `repeat(${ROWS}, 1fr)`, gap: "0.5rem", paddingInline: "0.5rem"}}
            >
                {lines.map(line => (
                    <LineKey key={`${line.key.provider}/${line.key.id}`} line={line} />
                ))}
            </div>
        </div>
    );
}

const TYPE_LABELS: Record<LineType, string> = {
    hotline: "HOT",
    coldline: "COLD",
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
                "h-full rounded leading-[1.125rem]",
                color === "gray" ? "p-1.5" : "p-[calc(0.375rem+1px)]",
                unavailable && "text-gray-500",
            )}
            style={{width: "6.25rem"}}
            title={line.callsign ?? undefined}
            onClick={() => void pressLine(line)}
        >
            <ButtonLabel label={line.label} />
            <p className="text-xs font-normal">{TYPE_LABELS[line.type]}</p>
        </Button>
    );
}

export default PhonePage;
