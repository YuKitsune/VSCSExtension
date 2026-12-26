import {clsx} from "clsx";
import speaker from "../assets/speaker.svg";
import {setReceive, useVscsStore} from "../lib/store.ts";
import {useTxKey} from "../lib/tx-key.ts";
import type {RadioStation} from "../lib/types.ts";
import Button from "./Button.tsx";

// The three-way split frequency key from the vacs client (components/radio/FrequencyObject.tsx), without the callsign of
// who is transmitting: the name on the left, Rx and Tx on the right. Not on the radio panel now, but kept to use again.
// Pressing the name (onSelect) is the caller's. The name flashes red (isBlockedFlash) while a station blocks the
// controller on it. A click on Tx turns TX on or off; holding it transmits on that frequency alone (useTxKey).
function SplitFrequencyObject(props: {
    station: RadioStation;
    isTransmitting: boolean;
    isBlockedFlash: boolean;
    isSplit: boolean;
    onSelect: () => void;
}) {
    const {station, isTransmitting} = props;
    // Observers may listen, but not transmit
    const isObserver = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const isRxActive = station.receiving;
    const isTxActive = isTransmitting && station.transmit;
    const tx = useTxKey(station, !isObserver);

    let txColor: "blue" | "cornflower" | "emerald" | "gray" = "gray";
    // Blue while held, until the transmission starts, as push to talk
    if (tx.isHeld && !isTxActive) txColor = "blue";
    else if (station.transmit) txColor = isTxActive ? "cornflower" : "emerald";

    let rxColor: "cornflower" | "emerald" | "gray" = "gray";
    if (station.receive) rxColor = isRxActive || isTxActive ? "cornflower" : "emerald";

    return (
        <div
            className={clsx(
                "grid grid-rows-2 h-[6.188rem] bg-gray-300 rounded-md border-gray-800 override-gray",
                props.isSplit ? "grid-cols-[58%_42%] w-40" : "grid-cols-[55%_45%] w-[10.5rem]",
            )}
        >
            <div className="border border-gray-800 rounded-tl-md rounded-bl-md row-span-2">
                <Button
                    color="gray"
                    onClick={props.onSelect}
                    className={clsx(
                        "h-full w-full !outline-0 rounded-tr-none rounded-br-none rounded-tl-md rounded-bl-md flex flex-col justify-center items-center font-semibold",
                        // Only the colour changes, so the key keeps its size as it flashes
                        props.isBlockedFlash && "!bg-red-500",
                    )}
                >
                    <div className="flex-1 min-h-0 flex flex-col justify-center">
                        <p className={clsx("leading-5", callsignTextSize(station.name.length))}>{station.name}</p>
                        <p className="text-lg leading-5">{(station.frequency / 1_000_000).toFixed(3)}</p>
                    </div>
                    <div className="w-full h-px bg-gray-700" />
                    <div className="w-full flex-1 min-h-0">
                        <div className="h-full flex items-center pl-2.5 pr-1">
                            <img
                                src={speaker}
                                alt="Speaker"
                                className={clsx("w-6 h-6 shrink-0", !station.receive && "opacity-50")}
                            />
                        </div>
                    </div>
                </Button>
            </div>
            <div className="border border-l-0 border-gray-800 rounded-tr-md">
                <Button
                    color={rxColor}
                    className="h-full w-full !outline-0 !rounded-none !rounded-tr-md flex justify-center items-center font-semibold text-lg"
                    onClick={() => void setReceive(station, !station.receive)}
                >
                    Rx
                </Button>
            </div>
            <div className="border border-l-0 border-t-0 border-gray-800 rounded-br-md">
                <Button
                    color={txColor}
                    className={clsx(
                        "h-full w-full !outline-0 !rounded-none !rounded-br-md flex justify-center items-center font-semibold text-lg touch-none select-none",
                        isObserver && "text-gray-500",
                    )}
                    disabled={isObserver}
                    {...tx.handlers}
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

export default SplitFrequencyObject;
