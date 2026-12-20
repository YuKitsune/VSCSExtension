import incoming from "../../assets/call-list/incoming.svg";
import incomingX from "../../assets/call-list/incoming-x.svg";
import outgoing from "../../assets/call-list/outgoing.svg";
import outgoingX from "../../assets/call-list/outgoing-x.svg";
import {useState} from "react";
import {call, clearCalls, useVscsStore} from "../../lib/store.ts";
import {type CallRecord, type CoordinationLine, sameLine} from "../../lib/types.ts";
import Button from "../Button.tsx";
import List from "./List.tsx";

// The vacs client's call list (components/telephone/CallList.tsx): the calls of this session, newest first, each with
// its direction and whether it was answered, its time, the position and the callsign. A call can be made again from it.
function CallList() {
    const calls = useVscsStore(state => state.calls);
    const lines = useVscsStore(state => state.lines);
    const linked = useVscsStore(state => state.linked);
    const [selected, setSelected] = useState(0);

    const chosen = calls[selected];
    const line = chosen === undefined ? undefined : coldLineFor(chosen, lines);

    return (
        <div className="w-full h-full flex flex-col gap-3 p-3">
            <List
                className="w-full flex-1 min-h-0"
                items={calls}
                selected={selected}
                onSelect={setSelected}
                header={[{title: "Name", className: "col-span-2"}, {title: "Callsign"}]}
                columns={["4rem", "1fr", "1fr"]}
                row={c => [
                    <div className="w-full h-full flex flex-col justify-between items-center py-0.5">
                        <CallStatus call={c} />
                        <p className="tracking-wider leading-4 text-sm">{time(c)}</p>
                    </div>,
                    <p className="truncate">{c.name}</p>,
                    <p className="truncate">{c.callsign ?? ""}</p>,
                ]}
            />
            <div className="h-16 w-full shrink-0 flex justify-between">
                <Button color="gray" className="h-full w-28" onClick={() => void clearCalls()}>
                    <p>
                        Delete
                        <br />
                        List
                    </p>
                </Button>
                <Button
                    color="gray"
                    className="w-56 h-full text-xl"
                    disabled={!linked || line === undefined || !line.available || line.state !== "idle"}
                    onClick={() => line !== undefined && void call(line.key)}
                >
                    Call
                </Button>
            </div>
        </div>
    );
}

// Green for incoming and blue for outgoing, crossed in red when the call ended without being answered
function CallStatus({call}: {call: CallRecord}) {
    const missed = call.ended && !call.answered;
    const [src, label] =
        call.direction === "incoming"
            ? missed
                ? [incomingX, "Incoming, unanswered"]
                : [incoming, "Incoming"]
            : missed
              ? [outgoingX, "Outgoing, unanswered"]
              : [outgoing, "Outgoing"];

    return <img src={src} alt={label} title={label} className="flex-1 min-h-0 max-h-6" draggable={false} />;
}

// The coldline to call a call's position again: its own line if that is a coldline, or else the coldline to the same
// position (the same callsign, or failing that the same key text). A call from the list always rings first, even
// when the call was on a hotline.
function coldLineFor(call: CallRecord, lines: CoordinationLine[]) {
    const coldlines = lines.filter(l => l.type === "coldline");
    return (
        coldlines.find(l => sameLine(l.key, call.line)) ??
        (call.callsign !== null ? coldlines.find(l => l.callsign === call.callsign) : undefined) ??
        coldlines.find(l => l.label.join(" ") === call.name)
    );
}

// The call's time, hh:mm in UTC as the clock shows it
function time(call: CallRecord) {
    const date = new Date(call.time);
    return `${String(date.getUTCHours()).padStart(2, "0")}:${String(date.getUTCMinutes()).padStart(2, "0")}`;
}

export default CallList;
