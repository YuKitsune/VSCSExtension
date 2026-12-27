import {clsx} from "clsx";
import {type ReactNode, type RefObject, useEffect, useRef, useState} from "react";
import AddFrequencyDialog from "../components/AddFrequencyDialog.tsx";
import Button from "../components/Button.tsx";
import FrequencyIcons from "../components/FrequencyIcons.tsx";
import SplitFrequencyObject from "../components/SplitFrequencyObject.tsx";
import {useBlockedFlash} from "../lib/blink.ts";
import {shownBlocked} from "../lib/features/alerts.ts";
import {
    coupleFrequencies,
    removeStation,
    uncoupleFrequencies,
    useVscsStore,
} from "../lib/store.ts";
import type {RadioStation} from "../lib/types.ts";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";

/** The radio panel's fixed tabs, and each tab's grid of keys. */
export const RADIO_TABS = 4;
const COLUMNS = 3;
const ROWS = 5;
const PER_TAB = COLUMNS * ROWS;

/**
 * The size of a key until the panel is measured, the gaps between keys (down, and at least across), and the space above
 * and below them, in rem. The keys have no space at their sides, so the panel lines up with the top row of keys.
 */
const KEY_REM = 5.5;
const GAP_REM = 0.375;
const GAP_ACROSS_REM = 1;
const PADDING_REM = 0.375;

/** The panel reaches as far right as this key of the top row ends (the 4th, SPEAKER TONES), counted from 1. */
const ALIGN_WITH_TOP_KEY = 4;

/** The key's text: dark on the frequency colours, as on the real console. */
const KEY_TEXT = "#303030";

/**
 * The radio panel: the chosen tab's grid of frequency keys, three columns of five, filled down each column and
 * then on into the next, in the VSCS's order. A key with no frequency is blank; pressing it offers to add one. Pressing
 * a frequency's key opens its control window (FrequencyControl), and pressing it again closes it.
 */
function RadioPage({panel}: {panel: RadioPanel}) {
    const stations = useVscsStore(state => state.stations);
    const isOnSpeaker = useVscsStore(state => state.audioOptions.isAllAudioOnSpeaker);
    // A frequency where a station is blocking the controller flashes red
    const blockedFrequencies = useVscsStore(state => shownBlocked(state).frequencies);
    const flash = useBlockedFlash();
    const [isAdding, setIsAdding] = useState(false);

    const shown = stationsOnTab(stations, panel.page);

    return (
        <div className="relative w-full h-full overflow-hidden">
            <div
                className="w-min grid grid-flow-col"
                style={{
                    gridTemplateRows: `repeat(${ROWS}, ${panel.keySize}px)`,
                    gridTemplateColumns: `repeat(${COLUMNS}, ${panel.keySize}px)`,
                    rowGap: `${GAP_REM}rem`,
                    columnGap: `${panel.columnGap}px`,
                    padding: `${PADDING_REM}rem 0`,
                }}
            >
                {Array.from({length: PER_TAB}, (_, cell) => {
                    const station = shown[cell];
                    if (station === undefined) {
                        return (
                            <Button
                                key={`empty-${cell}`}
                                color="gray"
                                className="w-full h-full rounded"
                                onClick={() => setIsAdding(true)}
                            />
                        );
                    }

                    return (
                        <RadioKey
                            key={station.id}
                            station={station}
                            isOnSpeaker={isOnSpeaker}
                            isSelected={panel.selectedId === station.id}
                            isBlockedFlash={flash && blockedFrequencies.includes(station.frequency)}
                            onClick={() => panel.select(panel.selectedId === station.id ? undefined : station.id)}
                        />
                    );
                })}
            </div>
            {isAdding && <AddFrequencyDialog onClose={() => setIsAdding(false)} />}
        </div>
    );
}

/**
 * A frequency's key, split across: the top half in the frequency's colour (receive only, or receive and
 * transmit, or receiving a transmission, as vatSys's VSCS colours them), the bottom half green while Rx or Tx is on. Its
 * name and frequency are on top; where it is heard and whether it is cross-coupled below. Framed in the selected colour
 * while its control window is open.
 */
function RadioKey(props: {
    station: RadioStation;
    isOnSpeaker: boolean;
    isSelected: boolean;
    isBlockedFlash: boolean;
    onClick: () => void;
}) {
    const {station} = props;

    let top: string | undefined;
    if (props.isBlockedFlash) top = "#ef4444";
    else if (station.receiving) top = VSCS_COLOURS.receivingFrequency;
    else if (station.transmit) top = VSCS_COLOURS.activeFrequency;
    else if (station.receive) top = VSCS_COLOURS.frequencyWarning;

    const bottom = station.receive || station.transmit ? VSCS_COLOURS.activeFrequency : undefined;

    return (
        <button
            type="button"
            className={clsx(
                "w-full h-full rounded overflow-hidden flex flex-col font-semibold cursor-pointer bg-gray-300",
                "active:*:translate-x-px active:*:translate-y-px",
                props.isSelected
                    ? "border-4"
                    : "border-[3px] border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700",
            )}
            style={props.isSelected ? {borderColor: VSCS_COLOURS.selected} : undefined}
            onClick={props.onClick}
        >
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
                <FrequencyIcons station={station} isOnSpeaker={props.isOnSpeaker} />
            </div>
        </button>
    );
}

function nameTextSize(length: number): string {
    if (length <= 6) return "";
    if (length <= 8) return "text-sm";
    return "text-xs";
}

/**
 * A frequency's control window, beside the radio panel, two keys across and four down, each half as high as a
 * frequency's key: DEL removes the frequency; Rx and Tx turn receiving and transmitting on or off (holding Tx transmits
 * on it alone); ADD offers to add frequencies; COUPLE turns cross-coupling on or off (for every frequency, as vatSys
 * does). LSP (a loudspeaker for one frequency, which vatSys does not have) is not simulated: it shows whether AUDIO TO
 * LS sends every frequency to the loudspeaker.
 */
export function FrequencyControl({panel}: {panel: RadioPanel}) {
    const station = useVscsStore(state => state.stations.find(s => s.id === panel.selectedId));
    const transmitting = useVscsStore(state => state.transmitting);
    const isOnSpeaker = useVscsStore(state => state.audioOptions.isAllAudioOnSpeaker);
    const [isAdding, setIsAdding] = useState(false);

    // The frequency may be gone (removed, here or in vatSys): then there is no window
    if (station === undefined) {
        return isAdding ? <AddFrequencyDialog onClose={() => setIsAdding(false)} /> : null;
    }

    return (
        <div
            className="grid border-4 border-blue-700 bg-gray-400 rounded shadow-lg"
            style={{
                gridTemplateRows: `repeat(4, ${Math.floor(panel.keySize / 2)}px)`,
                gridTemplateColumns: `repeat(2, ${panel.keySize}px)`,
                padding: `${PADDING_REM}rem`,
            }}
        >
            <Button
                color="gray"
                className="w-full h-full rounded"
                onClick={() => {
                    panel.select(undefined);
                    void removeStation(station);
                }}
            >
                DEL
            </Button>
            {/* vatSys has one loudspeaker, for every frequency at once (AUDIO TO LS) */}
            <SegmentedKey label="LSP">
                <Segment isOn={isOnSpeaker} isDisabled>
                    1
                </Segment>
                <Segment isOn={false} isDisabled>
                    2
                </Segment>
                <Segment isOn={!isOnSpeaker} isDisabled>
                    OFF
                </Segment>
            </SegmentedKey>

            {/* The frequency, Rx and Tx: one key, split as the vacs client's frequency object */}
            <div className="min-h-0" style={{gridColumn: "1 / span 2", gridRow: "2 / span 2"}}>
                <SplitFrequencyObject
                    station={station}
                    isTransmitting={transmitting}
                    isBlockedFlash={false}
                    layout="fill"
                />
            </div>

            <Button color="gray" className="w-full h-full rounded" onClick={() => setIsAdding(true)}>
                ADD
            </Button>
            <SegmentedKey label="COUPLE">
                <Segment isOn={station.isCrossCoupled} onClick={() => void coupleFrequencies()}>
                    ON
                </Segment>
                <Segment isOn={!station.isCrossCoupled} onClick={() => void uncoupleFrequencies()}>
                    OFF
                </Segment>
            </SegmentedKey>

            {isAdding && <AddFrequencyDialog onClose={() => setIsAdding(false)} />}
        </div>
    );
}

// A key with its name on top and a choice of settings below, the one in force green
function SegmentedKey({label, children}: {label: string; children: ReactNode}) {
    return (
        <div className="w-full h-full rounded bg-gray-300 border-[3px] border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700 flex flex-col font-semibold">
            <p className="flex-1 min-h-0 flex justify-center items-center">{label}</p>
            <div className="flex-1 min-h-0 flex flex-row border-t border-gray-600">{children}</div>
        </div>
    );
}

function Segment(props: {isOn: boolean; isDisabled?: boolean; onClick?: () => void; children: ReactNode}) {
    return (
        <button
            type="button"
            className={clsx(
                "flex-1 min-w-0 text-sm border-r last:border-r-0 border-gray-600",
                props.isDisabled ? "cursor-not-allowed" : "cursor-pointer active:translate-y-px",
            )}
            style={props.isOn ? {backgroundColor: VSCS_COLOURS.activeFrequency, color: KEY_TEXT} : undefined}
            disabled={props.isDisabled}
            onClick={props.onClick}
        >
            {props.children}
        </button>
    );
}

export type RadioPanel = {
    /** For an element as high as the panel. */
    ref: RefObject<HTMLDivElement | null>;
    /** For the top row of keys, which the panel lines up with. */
    topRowRef: RefObject<HTMLDivElement | null>;
    /** The panel's width, as CSS. */
    width: string;
    /** A key's size, in px: square, as large as three fit across the panel and five down. */
    keySize: number;
    /** The gap between the columns of keys, in px: what is left across the panel, so the keys reach its edges. */
    columnGap: number;
    /** The tab shown, from 0. */
    page: number;
    choosePage: (page: number) => void;
    /** The frequency whose control window is open, if any. */
    selectedId: string | undefined;
    select: (id: string | undefined) => void;
};

/**
 * The radio panel's layout, and the tab and frequency chosen: as high as the element in ref, and as wide as the top row
 * of keys (in topRowRef) up to the end of its 4th key.
 */
export function useRadioPanel(): RadioPanel {
    const ref = useRef<HTMLDivElement>(null);
    const topRowRef = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);
    const [alignedWidth, setAlignedWidth] = useState(0);
    const [page, choosePage] = useState(0);
    const [selectedId, select] = useState<string | undefined>();

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    // The top row spreads its keys across the window, so where the key ends changes with the window's width
    useEffect(() => {
        const row = topRowRef.current;
        if (row === null) return;

        const measure = () => {
            // Offsets, not getBoundingClientRect: in a browser the UI zooms itself (CSS zoom), and the client rect is
            // zoomed while the panel's width is not. The row is the key's offset parent.
            const key = row.children.item(ALIGN_WITH_TOP_KEY - 1);
            if (!(key instanceof HTMLElement)) return;
            setAlignedWidth(key.offsetLeft + key.offsetWidth);
        };
        const observer = new ResizeObserver(measure);
        observer.observe(row);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const leastGap = GAP_ACROSS_REM * rem;
    // Square keys, as large as five fit down the panel and three across it (with the least gap between them)
    const fittingDown =
        height > 0 ? (height - 2 * PADDING_REM * rem - (ROWS - 1) * GAP_REM * rem) / ROWS : KEY_REM * rem;
    const fittingAcross = alignedWidth > 0 ? (alignedWidth - (COLUMNS - 1) * leastGap) / COLUMNS : fittingDown;
    const keySize = Math.max(1, Math.floor(Math.min(fittingDown, fittingAcross)));
    // The panel keeps its width, lined up with the top row, however large the keys: the gaps take the rest
    const columnGap = alignedWidth > 0 ? (alignedWidth - COLUMNS * keySize) / (COLUMNS - 1) : leastGap;
    const width = `${COLUMNS * keySize + (COLUMNS - 1) * columnGap}px`;

    return {ref, topRowRef, width, keySize, columnGap, page, choosePage, selectedId, select};
}

/** The frequencies on a tab of the radio panel. */
export function stationsOnTab(stations: RadioStation[], tab: number): RadioStation[] {
    return stations.slice(tab * PER_TAB, (tab + 1) * PER_TAB);
}

export default RadioPage;
