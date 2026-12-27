import {clsx} from "clsx";
import type {ButtonHTMLAttributes, CSSProperties} from "react";
import {useIsTransmittingOn} from "../lib/tx-key.ts";
import type {RadioStation} from "../lib/types.ts";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";
import FrequencyIcons from "./FrequencyIcons.tsx";

/** The key's text: dark on the frequency colours, as on the real console. */
const KEY_TEXT = "#303030";

/**
 * A frequency's key, split across: the top half in the frequency's colour (receive only, or receive and
 * transmit, or white while receiving on it, as vatSys's VSCS colours them), the bottom half green while Rx or Tx is on;
 * all of it white while transmitting on it, and all of it red while the blocked flash is on. Its
 * name and frequency are on top; whether it is cross-coupled below. Framed in the selected colour
 * while selected. Any other button props (its handlers) go to the button.
 */
function RadioKey(
    props: {
        station: RadioStation;
        isSelected?: boolean;
        isBlockedFlash: boolean;
    } & Omit<ButtonHTMLAttributes<HTMLButtonElement>, "type" | "style">,
) {
    const {station, isSelected = false, isBlockedFlash, className, ...button} = props;

    const isTransmitting = useIsTransmittingOn(station);

    let top: string | undefined;
    if (isBlockedFlash) top = "#ef4444";
    else if (station.receiving || isTransmitting) top = VSCS_COLOURS.receivingFrequency;
    else if (station.transmit) top = VSCS_COLOURS.activeFrequency;
    else if (station.receive) top = VSCS_COLOURS.frequencyWarning;

    let bottom: string | undefined;
    if (isBlockedFlash) bottom = "#ef4444";
    else if (isTransmitting) bottom = VSCS_COLOURS.receivingFrequency;
    else if (station.receive || station.transmit) bottom = VSCS_COLOURS.activeFrequency;

    return (
        <button
            type="button"
            className={clsx(
                "w-full h-full flex font-semibold cursor-pointer bg-gray-300 bevel bevel-r-md",
                "active:*:translate-x-px active:*:translate-y-px",
                // Padded as wide as its bevel, and the halves rounded to the surface's corners
                isSelected ? "bevel-4 p-1" : "bevel-3 p-[3px] bevel-light-gray-100 bevel-dark-gray-700",
                className,
            )}
            style={
                isSelected
                    ? ({"--bevel-light": VSCS_COLOURS.selected, "--bevel-dark": VSCS_COLOURS.selected} as CSSProperties)
                    : undefined
            }
            {...button}
        >
            <div className="w-full h-full bevel-surface flex flex-col">
                <div
                    className="w-full flex-1 min-h-0 flex flex-col justify-center items-center leading-5"
                    style={{backgroundColor: top, color: top === undefined ? undefined : KEY_TEXT}}
                >
                    <p className={clsx("max-w-full truncate", nameTextSize(station.name.length))}>{station.name}</p>
                    <p>{(station.frequency / 1_000_000).toFixed(2)}</p>
                </div>
                <div
                    className="w-full flex-1 min-h-0 flex flex-row justify-center items-center gap-1"
                    style={{backgroundColor: bottom, color: KEY_TEXT}}
                >
                    <FrequencyIcons station={station} />
                </div>
            </div>
        </button>
    );
}

function nameTextSize(length: number): string {
    if (length <= 6) return "";
    if (length <= 8) return "text-sm";
    return "text-xs";
}

export default RadioKey;
