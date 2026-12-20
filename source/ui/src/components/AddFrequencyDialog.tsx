import {createPortal} from "react-dom";
import {type FormEvent, useEffect, useState} from "react";
import {transport} from "../lib/transport.ts";
import type {StationOption} from "../lib/types.ts";
import Button from "./Button.tsx";

// Adds a station's frequencies to the VSCS, as vatSys's own add frequency page does: a station's name (typed, or one
// of the offered stations of the controller's position), and whether to add its whole group.
function AddFrequencyDialog(props: {onClose: () => void}) {
    const [options, setOptions] = useState<StationOption[]>([]);
    const [name, setName] = useState("");
    const [group, setGroup] = useState(false);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | undefined>();

    useEffect(() => {
        transport
            .invoke<StationOption[]>("radio_station_options")
            .then(setOptions)
            .catch((e: unknown) => setError(message(e)));
    }, []);

    const add = async (station: string) => {
        if (station.trim() === "") return;
        setBusy(true);
        setError(undefined);
        try {
            await transport.invoke("radio_add", {name: station.trim().toUpperCase(), group});
            props.onClose();
        } catch (e) {
            setError(message(e));
        } finally {
            setBusy(false);
        }
    };

    const submit = (event: FormEvent) => {
        event.preventDefault();
        void add(name);
    };

    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40" onClick={props.onClose}>
            <form
                className="w-[30rem] max-w-[95vw] max-h-[95vh] overflow-hidden flex flex-col gap-3 p-4 bg-gray-300 border-2 border-gray-700 rounded-md"
                onClick={e => e.stopPropagation()}
                onSubmit={submit}
            >
                <p className="text-lg font-bold">Add frequency</p>

                <label className="flex flex-col gap-1">
                    <span>Station</span>
                    <input
                        autoFocus
                        value={name}
                        onChange={e => setName(e.target.value.toUpperCase())}
                        placeholder="SY-N_APP"
                        autoCapitalize="characters"
                        autoCorrect="off"
                        spellCheck={false}
                        className="h-10 px-2 bg-white border-2 border-gray-700 rounded-sm font-semibold uppercase"
                    />
                </label>

                {options.length > 0 && (
                    <div className="flex flex-col gap-1">
                        <span className="text-sm">Your position's stations:</span>
                        <div className="flex flex-row flex-wrap gap-1">
                            {options.map(option => (
                                <Button
                                    key={option.callsign}
                                    color={option.callsign === name ? "blue" : "cyan"}
                                    className="h-12 w-auto min-w-[5.5rem] px-2 text-sm"
                                    title={option.callsign}
                                    onClick={() => setName(option.callsign)}
                                    disabled={busy}
                                >
                                    <p className="leading-4">{option.positionId ?? option.callsign}</p>
                                    {option.positionId !== null && (
                                        <p className="text-xs font-normal leading-4">{option.callsign}</p>
                                    )}
                                </Button>
                            ))}
                        </div>
                    </div>
                )}

                <div className="flex flex-row items-center gap-2">
                    <Button
                        color={group ? "blue" : "cyan"}
                        className="h-10 w-24"
                        onClick={() => setGroup(!group)}
                        disabled={busy}
                    >
                        Group
                    </Button>
                    <span className="text-sm">Add every frequency of the station's group, not only its own.</span>
                </div>

                {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}

                <div className="flex flex-row gap-2">
                    <Button color="gray" className="h-10 flex-1" onClick={props.onClose}>
                        Cancel
                    </Button>
                    <Button
                        color="green"
                        className="h-10 flex-1 text-white"
                        disabled={busy || name.trim() === ""}
                        onClick={() => void add(name)}
                    >
                        {busy ? "Adding..." : "Add"}
                    </Button>
                </div>
            </form>
        </div>,
        document.body,
    );
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default AddFrequencyDialog;
