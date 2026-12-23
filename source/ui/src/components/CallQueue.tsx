import {clsx} from "clsx";
import {useBlink} from "../lib/blink.ts";
import {lineColors} from "../lib/call-state-colors.ts";
import {answer, useVscsStore} from "../lib/store.ts";
import type {CoordinationLine} from "../lib/types.ts";
import Button from "./Button.tsx";
import ButtonLabel from "./ButtonLabel.tsx";

const ANSWER_KEY_SLOTS = 5;

/**
 * The call queue from the vacs client (components/CallQueue.tsx): the call display at the bottom shows the current
 * call, and the answer keys above it show the incoming calls in the order they rang in, the first in line at the bottom.
 * The queue has no limit: the calls past the answer keys wait out of sight, and move into view as those below are
 * answered. Pressing an answer key answers that call.
 */
function CallQueue() {
    const blink = useBlink();
    const lines = useVscsStore(state => state.lines);

    const current = lines.find(l => l.state === "connected") ?? lines.find(l => l.state === "outgoing");
    const incoming = lines
        .filter(l => l.state === "incoming")
        .sort((a, b) => (a.queuePosition ?? Number.MAX_SAFE_INTEGER) - (b.queuePosition ?? Number.MAX_SAFE_INTEGER))
        .slice(0, ANSWER_KEY_SLOTS);

    return (
        <div className="flex flex-col-reverse gap-2.5 pt-3 pr-px overflow-hidden [&>button]:shrink-0">
            {/* Call Display */}
            {current !== undefined ? (
                <QueueButton line={current} blink={blink} softDisabled />
            ) : (
                <div className="w-full h-16 shrink-0 border rounded-md"></div>
            )}

            {/* Answer Keys */}
            {incoming.map(line => (
                <QueueButton key={`${line.key.provider}/${line.key.id}`} line={line} blink={blink} onClick={() => answer(line.key)} />
            ))}
            {Array.from(Array(Math.max(ANSWER_KEY_SLOTS - incoming.length, 0)).keys()).map(index => (
                <div key={index} className="w-full h-16 shrink-0 border rounded-md"></div>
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
                "h-16 text-sm [&_p]:leading-[0.875rem]",
                color === "gray" ? "p-1.5" : "p-[calc(0.375rem+1px)]",
            )}
        >
            <ButtonLabel label={line.label.length > 0 ? line.label : [line.callsign ?? "?"]} />
        </Button>
    );
}

export default CallQueue;
