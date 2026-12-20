import {clsx} from "clsx";
import {useState} from "react";
import speaker from "../assets/speaker.svg";
import AddFrequencyDialog from "../components/AddFrequencyDialog.tsx";
import Button from "../components/Button.tsx";
import RemoveFrequencyDialog from "../components/RemoveFrequencyDialog.tsx";
import {setReceive, setTransmit, useVscsStore} from "../lib/store.ts";
import type {RadioStation} from "../lib/types.ts";

/** With this many frequencies, the Add tile goes: the split page has room for two columns of them. */
export const MAX_FREQUENCIES = 8;

/**
 * The VSCS frequencies as VACS frequency objects, down each column from the top and then into the next. Narrower
 * beside the direct access keys (split), as in the vacs client.
 */
function RadioPage({split = false}: {split?: boolean}) {
    const stations = useVscsStore(state => state.stations);
    const transmitting = useVscsStore(state => state.transmitting);
    const [adding, setAdding] = useState(false);
    const [removing, setRemoving] = useState<RadioStation | undefined>();

    return (
        // Down each column from the top, then on into the next column, scrolling sideways past the last
        <div
            className="relative w-full h-full overflow-x-auto overflow-y-hidden scrollbar-none"
            onWheel={e => {
                e.currentTarget.scrollLeft += e.deltaY;
            }}
        >
            <div className="h-full w-max p-1.5 flex flex-col flex-wrap content-start gap-2">
                {stations.map(station => (
                    <FrequencyObject
                        key={station.id}
                        station={station}
                        transmitting={transmitting}
                        split={split}
                        onSelect={() => setRemoving(station)}
                    />
                ))}
                {stations.length < MAX_FREQUENCIES && (
                    <AddFrequencyTile split={split} onClick={() => setAdding(true)} />
                )}
            </div>
            {stations.length === 0 && (
                <div className="absolute inset-0 pointer-events-none p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                    <p>No frequencies. Add one, or connect to VATSIM.</p>
                </div>
            )}
            {adding && <AddFrequencyDialog onClose={() => setAdding(false)} />}
            {removing !== undefined && (
                <RemoveFrequencyDialog station={removing} onClose={() => setRemoving(undefined)} />
            )}
        </div>
    );
}

// The size of a frequency object, after the last one, to add another
function AddFrequencyTile({split, onClick}: {split: boolean; onClick: () => void}) {
    return (
        <Button
            color="cyan"
            className={clsx(
                "h-[6.188rem] flex flex-col justify-center items-center text-lg",
                split ? "w-40" : "w-[10.5rem]",
            )}
            onClick={onClick}
            title="Add a frequency"
        >
            <p className="text-3xl leading-7">+</p>
            <p>Add</p>
        </Button>
    );
}

// From the vacs client (components/radio/FrequencyObject.tsx). The lower half shows who is transmitting. Pressing the
// name (onSelect) offers to remove the frequency.
function FrequencyObject(props: {station: RadioStation; transmitting: boolean; split: boolean; onSelect: () => void}) {
    const {station, transmitting} = props;
    const rxActive = station.receiving;
    const txActive = transmitting && station.transmit;

    return (
        <div
            className={clsx(
                "grid grid-rows-2 h-[6.188rem] bg-gray-300 rounded-md border-gray-800 override-gray",
                props.split ? "grid-cols-[58%_42%] w-40" : "grid-cols-[55%_45%] w-[10.5rem]",
            )}
        >
            <div className="border border-gray-800 rounded-tl-md rounded-bl-md row-span-2">
                <Button
                    color="gray"
                    title="Remove the frequency"
                    onClick={props.onSelect}
                    className="h-full w-full !outline-0 rounded-tr-none rounded-br-none rounded-tl-md rounded-bl-md flex flex-col justify-center items-center font-semibold"
                >
                    <div className="flex-1 min-h-0 flex flex-col justify-center">
                        <p className={clsx("leading-5", callsignTextSize(station.name.length))}>{station.name}</p>
                        <p className="text-lg leading-5">{(station.frequency / 1_000_000).toFixed(3)}</p>
                    </div>
                    <div className="w-full h-px bg-gray-700" />
                    <div className="w-full flex-1 min-h-0">
                        <div className="h-full flex justify-between items-center pl-2.5 pr-1 gap-1">
                            <img
                                src={speaker}
                                alt="Speaker"
                                className={clsx("w-6 h-6 shrink-0", !station.receive && "opacity-50")}
                            />
                            <p className="text-xs truncate" title={station.receivingCallsigns.join(", ")}>
                                {station.receivingCallsigns[0] ?? ""}
                            </p>
                        </div>
                    </div>
                </Button>
            </div>
            <div className="border border-l-0 border-gray-800 rounded-tr-md">
                <Button
                    color={station.receive ? (rxActive || txActive ? "cornflower" : "emerald") : "gray"}
                    className="h-full w-full !outline-0 !rounded-none !rounded-tr-md flex justify-center items-center font-semibold text-lg"
                    onClick={() => void setReceive(station, !station.receive)}
                >
                    Rx
                </Button>
            </div>
            <div className="border border-l-0 border-t-0 border-gray-800 rounded-br-md">
                <Button
                    color={station.transmit ? (txActive ? "cornflower" : "emerald") : "gray"}
                    className="h-full w-full !outline-0 !rounded-none !rounded-br-md flex justify-center items-center font-semibold text-lg"
                    onClick={() => void setTransmit(station, !station.transmit)}
                >
                    Tx
                </Button>
            </div>
        </div>
    );
}

function callsignTextSize(length: number): string {
    if (length <= 7) return "text-lg";
    if (length === 8) return "";
    if (length === 9) return "text-sm";
    return "text-xs";
}

export default RadioPage;
