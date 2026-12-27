import {useEffect, useState} from "react";
import {createPortal} from "react-dom";
import {useVscsStore} from "../lib/store.ts";
import {transport} from "../lib/transport.ts";
import type {StationOption} from "../lib/types.ts";
import Button from "./Button.tsx";
import List from "./telephone/List.tsx";

// The lists the dialog shows: the controller's own position's stations, every sector of the profile (from Sectors.xml,
// the own position's included), or the additional frequencies (from the extension's settings)
type Shown = "own" | "profile" | "additional";

// The characters of a callsign or a position ID (A-Z, 0-9, - and _), and the frequency's point
const FILTER_CHARACTERS = /^[A-Z0-9_.-]$/;

// Adds a station's frequencies to the VSCS. It opens on the controller's own position's stations. The profile's
// sectors, a long list, have a filter under the tabs, typed on keys of its own, so a tablet's keyboard does not come up
// (a computer's keys type into it too). Any number can be chosen, from any list, and are added together.
function AddFrequencyDialog(props: {onClose: () => void}) {
    const [options, setOptions] = useState<StationOption[] | undefined>();
    // The stations chosen to add, in the order they were chosen
    const [chosen, setChosen] = useState<string[]>([]);
    // The list shown (undefined: the default)
    const [shownList, setShownList] = useState<Shown | undefined>();
    const [filter, setFilter] = useState("");
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | undefined>();

    // Asked once the UI is linked to the extension (again, if the link drops while open)
    const linked = useVscsStore(state => state.linked);
    useEffect(() => {
        if (!linked) return;
        setError(undefined);
        transport
            .invoke<StationOption[]>("radio_station_options")
            .then(setOptions)
            .catch((e: unknown) => {
                setOptions([]);
                setError(message(e));
            });
    }, [linked]);

    const own = options?.filter(o => o.source === "ownPosition") ?? [];
    const profile = options?.filter(o => o.source === "profile") ?? [];
    const additional = options?.filter(o => o.source === "additional") ?? [];
    // The own position's stations, unless there are none
    const shown: Shown = shownList ?? (own.length > 0 || profile.length === 0 ? "own" : "profile");
    const isFiltered = shown === "profile";
    const listed = isFiltered ? profile.filter(o => matches(o, filter)) : shown === "own" ? own : additional;

    // A computer's keys type into the filter, as its own keys do
    useEffect(() => {
        if (!isFiltered) return;
        const onKey = (e: KeyboardEvent) => {
            if (e.ctrlKey || e.altKey || e.metaKey) return;
            if (e.key === "Backspace") setFilter(f => f.slice(0, -1));
            else if (e.key === "Escape") setFilter("");
            else if (FILTER_CHARACTERS.test(e.key.toUpperCase())) setFilter(f => f + e.key.toUpperCase());
            else return;
            e.preventDefault();
        };
        window.addEventListener("keydown", onKey);
        return () => window.removeEventListener("keydown", onKey);
    }, [isFiltered]);

    // Adds the chosen stations one after another, each with the frequencies AFV groups with it (ML-GUN_CTR brings
    // ML-BLA_CTR), as vatSys's own add frequency page does by default. Those that fail stay chosen, with what went
    // wrong; when all are added, the dialog closes.
    const add = async () => {
        if (chosen.length === 0) return;
        setBusy(true);
        setError(undefined);
        const failed: string[] = [];
        const errors: string[] = [];
        for (const name of chosen) {
            try {
                await transport.invoke("radio_add", {name, group: true});
            } catch (e) {
                failed.push(name);
                errors.push(`${name}: ${message(e)}`);
            }
        }
        setBusy(false);
        if (failed.length === 0) {
            props.onClose();
        } else {
            setChosen(failed);
            setError(errors.join("; "));
        }
    };

    const toggle = (name: string) =>
        setChosen(current => (current.includes(name) ? current.filter(n => n !== name) : [...current, name]));

    const show = (list: Shown) => {
        setShownList(list);
        setFilter("");
    };

    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40" onClick={props.onClose}>
            {/* Sized by the page (the UI's zoom scales vw and vh too), and scrolled when zoomed in too far for it all to
                fit, so the keys under the list can always be reached */}
            <div
                className="w-[48rem] max-w-[95%] h-[85%] overflow-y-auto flex flex-col gap-2 p-4 bg-gray-300 border-2 border-gray-700 rounded-md"
                onClick={e => e.stopPropagation()}
            >
                <p className="text-lg font-bold">Add frequency</p>

                {options === undefined ? (
                    <p className="grow">Loading the stations...</p>
                ) : (
                    <>
                        <div className="h-10 shrink-0 flex flex-row items-center gap-1">
                            <ListButton
                                label={`Your position (${own.length})`}
                                active={shown === "own"}
                                onClick={() => show("own")}
                            />
                            <ListButton
                                label={`Profile (${profile.length})`}
                                active={shown === "profile"}
                                onClick={() => show("profile")}
                            />
                            <ListButton
                                label={`Additional (${additional.length})`}
                                active={shown === "additional"}
                                onClick={() => show("additional")}
                            />
                        </div>

                        {isFiltered && (
                            // Typed on the keys under the list: not a text field, which would bring up a tablet's
                            // keyboard
                            <div className="h-10 shrink-0 px-2 flex items-center bg-yellow-50 border-2 border-t-gray-700 border-l-gray-700 border-r-gray-100 border-b-gray-100 rounded font-semibold">
                                {filter === "" ? (
                                    <span className="truncate font-normal text-slate-500">
                                        Callsign, position or frequency
                                    </span>
                                ) : (
                                    <span className="truncate">{filter}</span>
                                )}
                            </div>
                        )}

                        {listed.length === 0 ? (
                            <p className="grow min-h-[8rem] text-sm">{emptyText(shown, filter)}</p>
                        ) : (
                            <List
                                key={`${shown}/${filter}`}
                                className="w-full grow min-h-[8rem]"
                                items={listed}
                                selected={index => chosen.includes(listed[index].callsign)}
                                onSelect={index => !busy && toggle(listed[index].callsign)}
                                header={[{title: "Position"}, {title: "Callsign"}, {title: "Frequency"}]}
                                columns={["1fr", "2fr", "1fr"]}
                                row={o => [
                                    <p className="truncate">{o.positionId ?? ""}</p>,
                                    <p className="truncate">{o.callsign}</p>,
                                    <p className="truncate">{frequencyText(o)}</p>,
                                ]}
                            />
                        )}

                        {isFiltered && (
                            <FilterKeys
                                onType={character => setFilter(f => f + character)}
                                onDelete={() => setFilter(f => f.slice(0, -1))}
                                onClear={() => setFilter("")}
                            />
                        )}
                    </>
                )}

                {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}

                <div className="h-12 shrink-0 flex flex-row gap-2">
                    <Button color="gray" className="h-full w-32" onClick={props.onClose}>
                        Cancel
                    </Button>
                    <div className="grow" />
                    <Button
                        color="green"
                        className="h-full w-32 text-white"
                        disabled={busy || chosen.length === 0}
                        onClick={() => void add()}
                    >
                        {busy ? "Adding..." : chosen.length > 1 ? `Add ${chosen.length}` : "Add"}
                    </Button>
                </div>
            </div>
        </div>,
        document.body,
    );
}

// The filter's keys: the characters of a callsign (A-Z, 0-9, - and _) and the frequency's point, a key to delete the
// last one, and one to clear them all
function FilterKeys(props: {onType: (character: string) => void; onDelete: () => void; onClear: () => void}) {
    const rows = ["1234567890", "QWERTYUIOP-", "ASDFGHJKL_.", "ZXCVBNM"];

    return (
        <div className="shrink-0 grid grid-cols-11 gap-1">
            {/* Placed first, so the characters flow around it: after the digits */}
            <Button
                color="gray"
                className="h-9 w-full text-base col-start-11 row-start-1"
                onClick={props.onDelete}
            >
                ⌫
            </Button>
            {rows.map(row =>
                [...row].map(character => (
                    <Button
                        key={character}
                        color="gray"
                        className="h-9 w-full text-base"
                        onClick={() => props.onType(character)}
                    >
                        {character}
                    </Button>
                )),
            )}
            <Button color="gray" className="h-9 w-full text-base col-span-4" onClick={props.onClear}>
                Clear
            </Button>
        </div>
    );
}

// A key choosing which list is shown: blue while it is
function ListButton(props: {label: string; active: boolean; onClick: () => void}) {
    return (
        <Button
            color={props.active ? "selected" : "gray"}
            className="h-full w-auto shrink-0 px-3 text-sm whitespace-nowrap"
            onClick={props.onClick}
        >
            {props.label}
        </Button>
    );
}

const frequencyText = (option: StationOption) =>
    option.frequency !== null ? (option.frequency / 1_000_000).toFixed(3) : "---.---";

// A station matches if its callsign or position ID has the filter in it, or its frequency has the filter's digits in it
// ("1244" and "124.4" both find 124.400)
function matches(option: StationOption, filter: string): boolean {
    if (filter === "") return true;
    if (option.callsign.toUpperCase().includes(filter)) return true;
    if (option.positionId?.toUpperCase().includes(filter)) return true;
    const digits = filter.replace(/\./g, "");
    return /^[0-9]+$/.test(digits) && frequencyText(option).replace(".", "").includes(digits);
}

function emptyText(shown: Shown, filter: string): string {
    if (filter !== "") return `Nothing matches ${filter}.`;
    switch (shown) {
        case "own":
            return "None. Your position's stations are all on the VSCS already.";
        case "profile":
            return "None. The profile's sectors with a frequency are all on the VSCS already, or there are none.";
        case "additional":
            return "None. The additional frequencies in VSCSExtension.json are all on the VSCS already, or there are none.";
    }
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default AddFrequencyDialog;
