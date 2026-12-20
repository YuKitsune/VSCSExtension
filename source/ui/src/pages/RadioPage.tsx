import {clsx} from "clsx";
import speaker from "../assets/speaker.svg";
import Button from "../components/Button.tsx";
import {setReceive, setTransmit, useVscsStore} from "../lib/store.ts";
import type {RadioStation} from "../lib/types.ts";

/** The VSCS frequencies as VACS frequency objects, laid out from the bottom up as on the VACS radio page. */
function RadioPage() {
    const stations = useVscsStore(state => state.stations);
    const transmitting = useVscsStore(state => state.transmitting);

    if (stations.length === 0) {
        return (
            <div className="w-full h-full p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                <p>No frequencies. Add them on the vatSys VSCS, or connect to VATSIM.</p>
            </div>
        );
    }

    return (
        <div className="w-full h-full overflow-auto scrollbar-none flex flex-col-reverse">
            <div className="shrink-0 p-1.5 pr-0 pb-2 flex flex-wrap-reverse gap-2">
                {stations.map(station => (
                    <FrequencyObject key={station.id} station={station} transmitting={transmitting} />
                ))}
            </div>
        </div>
    );
}

// From the vacs client (components/radio/FrequencyObject.tsx). The lower half shows who is transmitting.
function FrequencyObject({station, transmitting}: {station: RadioStation; transmitting: boolean}) {
    const rxActive = station.receiving;
    const txActive = transmitting && station.transmit;

    return (
        <div className="grid grid-rows-2 h-[6.188rem] bg-gray-300 rounded-md border-gray-800 grid-cols-[55%_45%] w-[10.5rem] override-gray">
            <div className="border border-gray-800 rounded-tl-md rounded-bl-md row-span-2">
                <Button
                    color="gray"
                    softDisabled
                    className="h-full w-full !outline-0 rounded-tr-none rounded-br-none rounded-tl-md rounded-bl-md flex flex-col justify-center items-center font-semibold"
                >
                    <div className="flex-1 min-h-0 flex flex-col justify-center">
                        <p className={clsx("leading-5", callsignTextSize(station.name.length))}>{station.name}</p>
                        <p className="text-lg leading-5">{(station.frequency / 1_000_000).toFixed(3)}</p>
                    </div>
                    <div className="w-full h-px bg-gray-700" />
                    <div className="w-full flex-1 min-h-0">
                        <div className="h-full flex justify-between items-center pl-2.5 pr-1 gap-1">
                            <img src={speaker} alt="Speaker" className={clsx("w-6 h-6 shrink-0", !station.receive && "opacity-50")} />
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
