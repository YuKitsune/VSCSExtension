import {useEffect, useState} from "react";
import {createPortal} from "react-dom";
import {useVscsStore} from "../lib/store.ts";
import {transport} from "../lib/transport.ts";
import type {StationOption} from "../lib/types.ts";
import Button from "./Button.tsx";
import List from "./telephone/List.tsx";

// A station's key: 8.5rem by 3.5rem
const KEY_WIDTH_REM = 8.5;
const KEY_HEIGHT_REM = 3.5;

// Adds a station's frequencies to the VSCS: the controller's own position's stations first, as keys with their
// frequencies, then every AFV station in range, or the profile's other sectors (from Sectors.xml), in a list as the
// telephone's call list. Any number can be chosen, and are added together. Nothing to type, so a tablet's keyboard does
// not come up. The list moves with its arrow keys, as the page does not scroll.
function AddFrequencyDialog(props: {onClose: () => void}) {
    const [options, setOptions] = useState<StationOption[] | undefined>();
    // The stations chosen to add, in the order they were chosen
    const [chosen, setChosen] = useState<string[]>([]);
    // The list the grid shows: AFV's stations in range, or the profile's other sectors (undefined: the default)
    const [shownList, setShownList] = useState<"inRange" | "profile" | undefined>();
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

    // Adds the chosen stations one after another. Those that fail stay chosen, with what went wrong; when all are
    // added, the dialog closes.
    const add = async () => {
        if (chosen.length === 0) return;
        setBusy(true);
        setError(undefined);
        const failed: string[] = [];
        const errors: string[] = [];
        for (const name of chosen) {
            try {
                await transport.invoke("radio_add", {name, group: false});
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

    const own = options?.filter(o => o.source === "ownPosition") ?? [];
    const inRange = options?.filter(o => o.source === "inRange") ?? [];
    const profile = options?.filter(o => o.source === "profile") ?? [];
    // The stations in range, unless there are none or the profile's are chosen
    const list = shownList ?? (inRange.length === 0 && profile.length > 0 ? "profile" : "inRange");
    const listed = list === "profile" ? profile : inRange;

    const frequency = (option: StationOption) =>
        option.frequency !== null ? (option.frequency / 1_000_000).toFixed(3) : "---.---";

    const key = (option: StationOption) => (
        <Button
            key={option.callsign}
            color={chosen.includes(option.callsign) ? "blue" : "cyan"}
            className="shrink-0 px-1"
            style={{width: `${KEY_WIDTH_REM}rem`, height: `${KEY_HEIGHT_REM}rem`}}
            title={option.callsign}
            disabled={busy}
            onClick={() => toggle(option.callsign)}
        >
            <p className="w-full truncate leading-5 font-semibold">{option.positionId ?? option.callsign}</p>
            <p className="w-full truncate leading-4 text-sm font-normal">
                {frequency(option)}
                {option.positionId !== null && <span className="text-xs"> {option.callsign}</span>}
            </p>
        </Button>
    );

    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40" onClick={props.onClose}>
            <div
                className="w-[48rem] max-w-[95vw] h-[85vh] overflow-hidden flex flex-col gap-3 p-4 bg-gray-300 border-2 border-gray-700 rounded-md"
                onClick={e => e.stopPropagation()}
            >
                <p className="text-lg font-bold">Add frequency</p>

                {options === undefined ? (
                    <p className="grow">Loading the stations from AFV...</p>
                ) : (
                    <>
                        {own.length > 0 && (
                            <div className="flex flex-col gap-1 shrink-0">
                                <span className="text-sm font-semibold">Your position's stations</span>
                                <div className="flex flex-row flex-wrap gap-1">{own.map(key)}</div>
                            </div>
                        )}
                        <div className="grow min-h-0 flex flex-col gap-1">
                            <div className="h-9 shrink-0 flex flex-row items-center gap-1">
                                <span className="text-sm font-semibold">Other stations</span>
                                <ListButton
                                    label={`In range (${inRange.length})`}
                                    active={list === "inRange"}
                                    onClick={() => setShownList("inRange")}
                                />
                                <ListButton
                                    label={`Profile (${profile.length})`}
                                    active={list === "profile"}
                                    onClick={() => setShownList("profile")}
                                />
                            </div>
                            {listed.length === 0 ? (
                                <p className="grow text-sm">
                                    {list === "inRange"
                                        ? "None. Connect to VATSIM, with Audio for Voice, to see the stations in range."
                                        : "None. The profile has no other sectors with a frequency."}
                                </p>
                            ) : (
                                <List
                                    key={list}
                                    className="w-full grow min-h-0"
                                    items={listed}
                                    selected={index => chosen.includes(listed[index].callsign)}
                                    onSelect={index => !busy && toggle(listed[index].callsign)}
                                    header={[{title: "Position"}, {title: "Callsign"}, {title: "Frequency"}]}
                                    columns={["1fr", "2fr", "1fr"]}
                                    row={o => [
                                        <p className="truncate">{o.positionId ?? ""}</p>,
                                        <p className="truncate">{o.callsign}</p>,
                                        <p className="truncate">{frequency(o)}</p>,
                                    ]}
                                />
                            )}
                        </div>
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

// A key choosing which list the grid shows: blue while it is shown
function ListButton(props: {label: string; active: boolean; onClick: () => void}) {
    return (
        <Button
            color={props.active ? "blue" : "gray"}
            className="h-full w-auto px-3 text-sm whitespace-nowrap"
            onClick={props.onClick}
        >
            {props.label}
        </Button>
    );
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default AddFrequencyDialog;
