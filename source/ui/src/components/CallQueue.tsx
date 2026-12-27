import {clsx} from "clsx";
import {useRef} from "react";
import {useBlink} from "../lib/blink.ts";
import {lineColors} from "../lib/call-state-colors.ts";
import {useSize} from "../lib/size.ts";
import {answer, useVscsStore} from "../lib/store.ts";
import type {CoordinationLine} from "../lib/types.ts";
import Button from "./Button.tsx";
import ButtonLabel from "./ButtonLabel.tsx";

const ANSWER_KEY_SLOTS = 5;

/** A key's height (h-16) and the gap between keys (gap-2.5), in rem. */
const KEY_REM = 4;
const GAP_REM = 0.625;

/**
 * The call queue from the vacs client (components/CallQueue.tsx): the call display at the bottom shows the current
 * call, and the answer keys above it show the incoming calls in the order they rang in, the first in line at the bottom.
 * The queue has no limit: the calls past the answer keys wait out of sight, and move into view as those below are
 * answered. Pressing an answer key answers that call.
 *
 * It takes the height left under the telephone key and keeps its bottom in view: when that is too little for them all
 * (zoomed in far), the keys at the top go, whole, rather than any key being cut off.
 */
function CallQueue() {
    const blink = useBlink();
    const lines = useVscsStore(state => state.lines);

    const ref = useRef<HTMLDivElement>(null);
    const {height} = useSize(ref);
    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    // The keys that fit whole, the call display's included. All, until it is measured.
    const fitting = height > 0 ? Math.floor((height + GAP_REM * rem) / ((KEY_REM + GAP_REM) * rem)) : ANSWER_KEY_SLOTS + 1;
    const answerKeys = Math.min(ANSWER_KEY_SLOTS, Math.max(0, fitting - 1));

    const current = lines.find(l => l.state === "connected") ?? lines.find(l => l.state === "outgoing");
    const incoming = lines
        .filter(l => l.state === "incoming")
        .sort((a, b) => (a.queuePosition ?? Number.MAX_SAFE_INTEGER) - (b.queuePosition ?? Number.MAX_SAFE_INTEGER))
        .slice(0, answerKeys);

    return (
        <div ref={ref} className="flex-1 min-h-0 flex flex-col-reverse gap-2.5 pt-3 overflow-hidden [&>button]:shrink-0">
            {/* Call Display */}
            {fitting < 1 ? null : current !== undefined ? (
                <QueueButton line={current} blink={blink} softDisabled />
            ) : (
                <div className="w-full h-16 shrink-0"></div>
            )}

            {/* Answer Keys */}
            {incoming.map(line => (
                <QueueButton key={`${line.key.provider}/${line.key.id}`} line={line} blink={blink} onClick={() => answer(line.key)} />
            ))}
            {Array.from(Array(Math.max(answerKeys - incoming.length, 0)).keys()).map(index => (
                <div key={index} className="w-full h-16 shrink-0"></div>
            ))}
        </div>
    );
}

type QueueButtonProps = {
    line: CoordinationLine;
    blink: boolean;
    softDisabled?: boolean;
    onClick?: () => void;
};

function QueueButton({line, blink, softDisabled, onClick}: QueueButtonProps) {
    const lineColours = useVscsStore(state => state.lineColours);
    const {color, highlight, custom} = lineColors(line, blink, lineColours);

    return (
        <Button
            color={color}
            customColor={custom}
            highlight={highlight}
            softDisabled={softDisabled}
            onClick={onClick}
            className={clsx(
                "w-full h-16 text-sm [&_p]:leading-[0.875rem]",
                color === "gray" ? "p-1.5" : "p-[calc(0.375rem+1px)]",
            )}
        >
            <ButtonLabel label={line.label.length > 0 ? line.label : [line.callsign ?? "?"]} />
        </Button>
    );
}

export default CallQueue;
