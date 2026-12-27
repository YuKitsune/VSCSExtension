import {clsx} from "clsx";
import {type RefObject, useEffect, useRef, useState} from "react";
import speaker from "../assets/speaker.svg";
import AddFrequencyDialog from "../components/AddFrequencyDialog.tsx";
import Button from "../components/Button.tsx";
import RemoveFrequencyDialog from "../components/RemoveFrequencyDialog.tsx";
import {useBlockedFlash} from "../lib/blink.ts";
import {shownBlocked} from "../lib/features/alerts.ts";
import {setReceive, useVscsStore} from "../lib/store.ts";
import {useTxKey} from "../lib/tx-key.ts";
import type {RadioStation} from "../lib/types.ts";

/**
 * The VSCS frequencies as VACS frequency objects, down each column from the top and then into the next. Narrower
 * beside the direct access keys (split), as in the vacs client. Only the chosen page's (useRadioPanel), and the Add tile
 * after the last one.
 */
function RadioPage({split = false, panel}: {split?: boolean; panel: RadioPanel}) {
    const stations = useVscsStore(state => state.stations);
    const transmitting = useVscsStore(state => state.transmitting);
    // A frequency where a station is blocking the controller flashes red
    const blockedFrequencies = useVscsStore(state => shownBlocked(state).frequencies);
    const flash = useBlockedFlash();
    const [isAdding, setIsAdding] = useState(false);
    const [removing, setRemoving] = useState<RadioStation | undefined>();

    return (
        // Down each column from the top, then on into the next column. The VSCS does not scroll.
        <div className="relative w-full h-full overflow-hidden">
            <div className="h-full w-max p-1.5 flex flex-col flex-wrap content-start gap-2">
                {stations.slice(panel.page * panel.pageSize, (panel.page + 1) * panel.pageSize).map(station => (
                    <FrequencyObject
                        key={station.id}
                        station={station}
                        transmitting={transmitting}
                        blockedFlash={flash && blockedFrequencies.includes(station.frequency)}
                        split={split}
                        onSelect={() => setRemoving(station)}
                    />
                ))}
                {panel.hasAddTile && panel.page === panel.pageCount - 1 && (
                    <AddFrequencyTile split={split} onClick={() => setIsAdding(true)} />
                )}
            </div>
            {stations.length === 0 && (
                <div className="absolute inset-0 pointer-events-none p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                    <p>No frequencies.</p>
                </div>
            )}
            {isAdding && <AddFrequencyDialog onClose={() => setIsAdding(false)} />}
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
        >
            <p className="text-3xl leading-7">+</p>
            <p>Add</p>
        </Button>
    );
}

// From the vacs client (components/radio/FrequencyObject.tsx), without the callsign of who is transmitting. Pressing the
// name (onSelect) offers to remove the frequency. The name flashes red (blockedFlash) while a station blocks the
// controller on it. A click on Tx turns TX on or off; holding it transmits on that frequency alone (useTxKey).
function FrequencyObject(props: {
    station: RadioStation;
    transmitting: boolean;
    blockedFlash: boolean;
    split: boolean;
    onSelect: () => void;
}) {
    const {station, transmitting} = props;
    // Observers may listen, but not transmit
    const observer = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const rxActive = station.receiving;
    const txActive = transmitting && station.transmit;
    const tx = useTxKey(station, !observer);

    return (
        <div
            className={clsx(
                "grid grid-rows-2 h-[6.188rem] bg-gray-300 rounded-md border-gray-800 override-gray outline outline-1 outline-black -outline-offset-1",
                props.split ? "grid-cols-[58%_42%] w-40" : "grid-cols-[55%_45%] w-[10.5rem]",
            )}
        >
            <div className="border border-gray-800 rounded-tl-md rounded-bl-md row-span-2">
                <Button
                    color="gray"
                    onClick={props.onSelect}
                    className={clsx(
                        "h-full w-full bevel-no-edge bevel-square-tr bevel-square-br flex flex-col justify-center items-center font-semibold",
                        // Only the colour changes, so the key keeps its size as it flashes
                        props.blockedFlash && "!bg-red-500",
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
                    color={station.receive ? (rxActive || txActive ? "cornflower" : "emerald") : "gray"}
                    className="h-full w-full bevel-no-edge bevel-square-tl bevel-square-br bevel-square-bl flex justify-center items-center font-semibold text-lg"
                    onClick={() => void setReceive(station, !station.receive)}
                >
                    Rx
                </Button>
            </div>
            <div className="border border-l-0 border-t-0 border-gray-800 rounded-br-md">
                <Button
                    // Blue while held, until the transmission starts, as push to talk
                    color={tx.isHeld && !txActive ? "blue" : station.transmit ? (txActive ? "cornflower" : "emerald") : "gray"}
                    className={clsx(
                        "h-full w-full bevel-no-edge bevel-square-tl bevel-square-tr bevel-square-bl flex justify-center items-center font-semibold text-lg touch-none select-none",
                        observer && "text-gray-500",
                    )}
                    disabled={observer}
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

// The panel's layout (split): frequency objects 10rem wide and 6.188rem high, 0.5rem apart, inside 0.375rem of
// padding. The panel has no frame.
const OBJECT_WIDTH_REM = 10;
const OBJECT_HEIGHT_REM = 6.188;
const GAP_REM = 0.5;
const PADDING_REM = 0.375;
const BORDERS_PX = 0;

const MAX_COLUMNS = 3;

// As many tabs as fit under three columns. Once their pages are full, the Add tile goes.
const MAX_PAGES = 5;

export type RadioPanel = {
    /** For an element as high as the panel. */
    ref: RefObject<HTMLDivElement | null>;
    width: string;
    /** The page shown, from 0. */
    page: number;
    pageCount: number;
    /** How many items (the frequencies, and the Add tile) a page has room for. */
    pageSize: number;
    choosePage: (page: number) => void;
    hasAddTile: boolean;
};

/**
 * The radio panel's layout: as many columns as its items (the frequencies, and the Add tile) need at the height of the
 * element in the ref, up to a page of them. The rest go on more pages, chosen by the panel's tabs, so the panel never
 * pushes the direct access keys and the calls out of the window.
 */
export function useRadioPanel(): RadioPanel {
    const stations = useVscsStore(state => state.stations);
    const ref = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);
    const [chosenPage, choosePage] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const space = height - BORDERS_PX - 2 * PADDING_REM * rem + GAP_REM * rem;
    const perColumn = height > 0 ? Math.max(1, Math.floor(space / ((OBJECT_HEIGHT_REM + GAP_REM) * rem))) : 4;
    const pageSize = MAX_COLUMNS * perColumn;
    const hasAddTile = stations.length < MAX_PAGES * pageSize;
    const items = hasAddTile ? stations.length + 1 : stations.length;
    const pageCount = Math.ceil(items / pageSize);
    // Every page is as wide as the first, so the panel keeps its width as the pages change
    const count = Math.min(MAX_COLUMNS, Math.ceil(items / perColumn));

    const width =
        `calc(${count} * ${OBJECT_WIDTH_REM}rem + ${count - 1} * ${GAP_REM}rem` +
        ` + ${2 * PADDING_REM}rem + ${BORDERS_PX}px)`;
    // The page chosen may be gone, as frequencies are removed or the window grows
    const page = Math.min(chosenPage, pageCount - 1);
    return {ref, width, page, pageCount, pageSize, choosePage, hasAddTile};
}

export default RadioPage;
