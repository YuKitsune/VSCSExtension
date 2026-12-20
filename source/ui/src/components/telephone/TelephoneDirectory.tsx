import {useMemo, useState} from "react";
import {call, useVscsStore} from "../../lib/store.ts";
import Button from "../Button.tsx";
import List from "./List.tsx";

// The vacs client's telephone directory (components/telephone/TelephoneDirectory.tsx): everyone who can be called now,
// by position, with a search. Here they are the coldlines with someone at the other end, which includes those on no
// direct access tab. A call from here always rings first: hotlines are left out.
function TelephoneDirectory() {
    const lines = useVscsStore(state => state.lines);
    const linked = useVscsStore(state => state.linked);
    const [search, setSearch] = useState("");
    const [selected, setSelected] = useState(0);

    const entries = useMemo(() => {
        const text = search.trim().toLowerCase();
        return lines
            .filter(l => l.type === "coldline" && l.available)
            .map(l => ({line: l, position: l.label.join(" ")}))
            .filter(
                e =>
                    text === "" ||
                    e.position.toLowerCase().includes(text) ||
                    (e.line.callsign ?? "").toLowerCase().includes(text),
            )
            .sort((a, b) => a.position.localeCompare(b.position));
    }, [lines, search]);

    const entry = entries[selected];

    return (
        <div className="w-full h-full flex flex-col gap-3 p-3">
            <List
                className="w-full flex-1 min-h-0"
                items={entries}
                selected={selected}
                onSelect={setSelected}
                header={[{title: "Position"}, {title: "Client"}]}
                columns={["1fr", "3fr"]}
                row={e => [
                    <p className="truncate">{e.position}</p>,
                    <p className="truncate">{e.line.callsign ?? ""}</p>,
                ]}
            />
            <div className="h-16 w-full shrink-0 flex justify-between items-center gap-3">
                <label className="flex gap-2 items-center font-semibold">
                    Search
                    <input
                        type="text"
                        className="w-44 px-2 py-1.5 border border-gray-700 bg-yellow-50 font-semibold rounded focus:border-blue-500 focus:outline-none"
                        value={search}
                        onChange={e => {
                            setSearch(e.target.value);
                            setSelected(0);
                        }}
                        onKeyDown={e => e.key === "Enter" && e.currentTarget.blur()}
                    />
                </label>
                <Button
                    color="gray"
                    className="w-56 h-full text-xl"
                    disabled={!linked || entry === undefined || entry.line.state !== "idle"}
                    onClick={() => entry !== undefined && void call(entry.line.key)}
                >
                    Call
                </Button>
            </div>
        </div>
    );
}

export default TelephoneDirectory;
