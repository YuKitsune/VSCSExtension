import {createPortal} from "react-dom";
import {useState} from "react";
import {removeStation, useVscsStore} from "../lib/store.ts";
import type {RadioStation} from "../lib/types.ts";
import Button from "./Button.tsx";

// Offers to remove a frequency from the VSCS, as the vacs client asks before something it cannot undo
// (components/overlays/ConnectionTerminateOverlay.tsx): a grey box with a red bevel over the dimmed VSCS.
function RemoveFrequencyDialog({station, onClose}: {station: RadioStation; onClose: () => void}) {
    const [busy, setBusy] = useState(false);
    const frequency = (station.frequency / 1_000_000).toFixed(3);

    const remove = async () => {
        setBusy(true);
        await removeStation(station);
        setBusy(false);
        if (useVscsStore.getState().error === undefined) {
            onClose();
        }
    };

    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div
            className="z-50 fixed inset-0 flex justify-center items-center bg-[rgba(0,0,0,0.5)]"
            onClick={busy ? undefined : onClose}
        >
            <div
                className="bg-gray-300 border-4 border-t-red-500 border-l-red-500 border-b-red-700 border-r-red-700 rounded w-[25rem] max-w-[95vw] py-2"
                onClick={e => e.stopPropagation()}
            >
                <p className="w-full text-center text-lg font-semibold break-words">
                    {station.name} {frequency}
                </p>
                <p className="w-full text-center break-words mb-2">Remove this frequency from the VSCS?</p>
                <div className="w-full flex flex-row gap-2 justify-center items-center mb-2 [&>button]:h-14 [&>button]:w-28">
                    <Button color="gray" onClick={onClose} disabled={busy}>
                        Cancel
                    </Button>
                    <Button color="red" className="text-white" onClick={() => void remove()} disabled={busy}>
                        {busy ? "Removing..." : "Remove"}
                    </Button>
                </div>
                {station.transmit && (
                    <p className="w-full text-center text-sm font-semibold">TX is selected on this frequency.</p>
                )}
            </div>
        </div>,
        document.body,
    );
}

export default RemoveFrequencyDialog;
