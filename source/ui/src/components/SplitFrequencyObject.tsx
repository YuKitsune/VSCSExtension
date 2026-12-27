import {clsx} from "clsx";
import {setReceive, useVscsStore} from "../lib/store.ts";
import {useTxKey} from "../lib/tx-key.ts";
import type {RadioStation} from "../lib/types.ts";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";
import Button from "./Button.tsx";
import FrequencyIcons from "./FrequencyIcons.tsx";

/**
 * How large the key is: the vacs client's frequency object beside the direct access keys (narrow) or on its own (wide),
 * or as large as the space it is in, split down the middle (fill).
 */
export type SplitFrequencyLayout = "narrow" | "wide" | "fill";

const LAYOUTS: Record<SplitFrequencyLayout, string> = {
    narrow: "h-[6.188rem] w-40 grid-cols-[58%_42%]",
    wide: "h-[6.188rem] w-[10.5rem] grid-cols-[55%_45%]",
    fill: "h-full w-full grid-cols-2",
};

// The three-way split frequency key from the vacs client (components/radio/FrequencyObject.tsx), without the callsign of
// who is transmitting: the name and frequency on the left, with whether it is cross-coupled below; Rx and Tx on the right, in the selected colour while on (cornflower while receiving or transmitting). Pressing
// the name (onSelect) is the caller's; without onSelect it does not press. The name flashes red (isBlockedFlash) while a
// station blocks the controller on it. A click on Tx turns TX on or off; holding it transmits on that frequency alone
// (useTxKey).
function SplitFrequencyObject(props: {
    station: RadioStation;
    isTransmitting: boolean;
    isBlockedFlash: boolean;
    layout: SplitFrequencyLayout;
    onSelect?: () => void;
}) {
    const {station, isTransmitting} = props;
    // Observers may listen, but not transmit
    const isObserver = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const isRxActive = station.receiving;
    const isTxActive = isTransmitting && station.transmit;
    const tx = useTxKey(station, !isObserver);

    // On in the frequency green, as the radio keys have it; cornflower while receiving or transmitting
    let txColor: "blue" | "cornflower" | "gray" = "gray";
    let isTxGreen = false;
    // Blue while held, until the transmission starts, as push to talk
    if (tx.isHeld && !isTxActive) txColor = "blue";
    else if (isTxActive) txColor = "cornflower";
    else if (station.transmit) isTxGreen = true;

    let rxColor: "cornflower" | "gray" = "gray";
    let isRxGreen = false;
    if (station.receive && (isRxActive || isTxActive)) rxColor = "cornflower";
    else if (station.receive) isRxGreen = true;

    return (
        <div className={clsx("grid grid-rows-2 bg-gray-300 rounded-md border-gray-800 override-gray outline outline-1 outline-black -outline-offset-1", LAYOUTS[props.layout])}>
            <div className="border border-gray-800 rounded-tl-md rounded-bl-md row-span-2">
                <Button
                    color="gray"
                    onClick={props.onSelect}
                    softDisabled={props.onSelect === undefined}
                    className={clsx(
                        "h-full w-full bevel-no-edge bevel-square-tr bevel-square-br flex flex-col justify-center items-center font-semibold",
                        props.onSelect === undefined && "cursor-default",
                        // Only the colour changes, so the key keeps its size as it flashes
                        props.isBlockedFlash && "!bg-red-500",
                    )}
                >
                    <div className="flex-1 min-h-0 flex flex-col justify-center">
                        <p className={clsx("leading-5", callsignTextSize(station.name.length))}>{station.name}</p>
                        <p className="text-lg leading-5">{(station.frequency / 1_000_000).toFixed(3)}</p>
                    </div>
                    <div className="w-full h-px bg-gray-700" />
                    <div className="w-full flex-1 min-h-0 flex flex-row justify-center items-center gap-1">
                        <FrequencyIcons station={station} />
                    </div>
                </Button>
            </div>
            <div className="border border-l-0 border-gray-800 rounded-tr-md">
                <Button
                    color={rxColor}
                    customColor={isRxGreen ? VSCS_COLOURS.activeFrequency : undefined}
                    className="h-full w-full bevel-no-edge bevel-square-tl bevel-square-br bevel-square-bl flex justify-center items-center font-semibold text-lg"
                    onClick={() => void setReceive(station, !station.receive)}
                >
                    Rx
                </Button>
            </div>
            <div className="border border-l-0 border-t-0 border-gray-800 rounded-br-md">
                <Button
                    color={txColor}
                    customColor={isTxGreen ? VSCS_COLOURS.activeFrequency : undefined}
                    className={clsx(
                        "h-full w-full bevel-no-edge bevel-square-tl bevel-square-tr bevel-square-bl flex justify-center items-center font-semibold text-lg touch-none select-none",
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
