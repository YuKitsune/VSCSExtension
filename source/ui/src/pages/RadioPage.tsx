import {clsx} from "clsx";
import {type ReactNode, type RefObject, useEffect, useRef, useState} from "react";
import AddFrequencyDialog from "../components/AddFrequencyDialog.tsx";
import Button from "../components/Button.tsx";
import FrequencyIcons from "../components/FrequencyIcons.tsx";
import {useBlockedFlash} from "../lib/blink.ts";
import {shownBlocked} from "../lib/features/alerts.ts";
import {
    coupleFrequencies,
    removeStation,
    setReceive,
    uncoupleFrequencies,
    useVscsStore,
} from "../lib/store.ts";
import {useTxKey} from "../lib/tx-key.ts";
import type {RadioStation} from "../lib/types.ts";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";

/** The radio panel's fixed tabs, and each tab's grid of keys. */
export const RADIO_TABS = 4;
const COLUMNS = 3;
const ROWS = 5;
const PER_TAB = COLUMNS * ROWS;

/** The largest a key gets, the gap between keys, and the space around them, in rem: as the direct access keys. */
const KEY_REM = 5.5;
const GAP_REM = 0.375;
const PADDING_REM = 0.375;

/** The key's text: dark on the frequency colours, as on the real console. */
const KEY_TEXT = "#303030";

/**
 * The radio panel: the chosen tab's grid of square frequency keys, three columns of five, filled down each column and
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
                    gap: `${GAP_REM}rem`,
                    padding: `${PADDING_REM}rem`,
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
 * A frequency's key, square and split across: the top half in the frequency's colour (receive only, or receive and
 * transmit, or receiving a transmission, as vatSys's VSCS colours them), the bottom half green while it transmits. Its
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

    const bottom = station.transmit ? VSCS_COLOURS.activeFrequency : undefined;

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
 * A frequency's control window, beside the radio panel: DEL removes the frequency; Rx and Tx turn receiving and
 * transmitting on or off (holding Tx transmits on it alone); ADD offers to add frequencies; COUPLE turns cross-coupling
 * on or off (for every frequency, as vatSys does). M and S, and LSP (a loudspeaker for one frequency, which vatSys does
 * not have), are not simulated: LSP shows whether AUDIO TO LS sends every frequency to the loudspeaker.
 */
export function FrequencyControl({panel}: {panel: RadioPanel}) {
    const station = useVscsStore(state => state.stations.find(s => s.id === panel.selectedId));
    const transmitting = useVscsStore(state => state.transmitting);
    const isOnSpeaker = useVscsStore(state => state.audioOptions.isAllAudioOnSpeaker);
    // Observers may listen, but not transmit
    const isObserver = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const [isAdding, setIsAdding] = useState(false);

    // The frequency may be gone (removed, here or in vatSys): then there is no window
    if (station === undefined) {
        return isAdding ? <AddFrequencyDialog onClose={() => setIsAdding(false)} /> : null;
    }

    const size = panel.keySize;
    return (
        <div
            className="grid border-4 border-blue-700 bg-gray-400 rounded shadow-lg"
            style={{
                gridTemplateRows: `repeat(${ROWS}, ${size}px)`,
                gridTemplateColumns: `repeat(2, ${size}px)`,
                gap: `${GAP_REM}rem`,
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
            <NotSimulatedKey label="M S" />

            <div className="w-full h-full rounded bg-gray-300 border-[3px] border-gray-400 flex flex-col justify-center items-center font-semibold leading-5">
                <p className="text-sm max-w-full truncate">{station.name}</p>
                <p>{(station.frequency / 1_000_000).toFixed(3)}</p>
            </div>
            <Button
                color={station.receive ? "selected" : "gray"}
                className="w-full h-full rounded text-lg"
                onClick={() => void setReceive(station, !station.receive)}
            >
                Rx
            </Button>

            <div className="w-full h-full rounded bg-gray-300 border-[3px] border-gray-400 flex flex-row justify-center items-center gap-1">
                <FrequencyIcons station={station} isOnSpeaker={isOnSpeaker} className="w-7 h-7" />
            </div>
            <TxKey station={station} isTransmitting={transmitting} isObserver={isObserver} />

            <Button color="gray" className="w-full h-full rounded" onClick={() => setIsAdding(true)}>
                ADD
            </Button>
            <NotSimulatedKey label="M S" />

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

// Turns TX on or off; held, transmits on the frequency alone (useTxKey). Blue while held, until the transmission starts,
// as push to talk.
function TxKey(props: {station: RadioStation; isTransmitting: boolean; isObserver: boolean}) {
    const tx = useTxKey(props.station, !props.isObserver);
    const isTxActive = props.isTransmitting && props.station.transmit;

    let color: "blue" | "selected" | "gray" = "gray";
    if (tx.isHeld && !isTxActive) color = "blue";
    else if (props.station.transmit) color = "selected";

    return (
        <Button
            color={color}
            className={clsx("w-full h-full rounded text-lg touch-none select-none", props.isObserver && "text-gray-500")}
            disabled={props.isObserver}
            {...tx.handlers}
        >
            Tx
        </Button>
    );
}

// A key of functions the VSCS does not have (M and S), shown disabled
function NotSimulatedKey({label}: {label: string}) {
    return (
        <div className="w-full h-full grid grid-cols-2 gap-0.5">
            {label.split(" ").map(part => (
                <Button key={part} color="gray" className="w-full h-full rounded text-gray-500" disabled>
                    {part}
                </Button>
            ))}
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
    /** The panel's width, as CSS. */
    width: string;
    /** The size of a key, in px: as large as five rows fit in the panel's height, up to the direct access keys'. */
    keySize: number;
    /** The tab shown, from 0. */
    page: number;
    choosePage: (page: number) => void;
    /** The frequency whose control window is open, if any. */
    selectedId: string | undefined;
    select: (id: string | undefined) => void;
};

/** The radio panel's layout, at the height of the element in the ref, and the tab and frequency chosen. */
export function useRadioPanel(): RadioPanel {
    const ref = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);
    const [page, choosePage] = useState(0);
    const [selectedId, select] = useState<string | undefined>();

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const largest = KEY_REM * rem;
    const fitting = (height - 2 * PADDING_REM * rem - (ROWS - 1) * GAP_REM * rem) / ROWS;
    const keySize = height > 0 ? Math.max(1, Math.min(largest, Math.floor(fitting))) : largest;
    const width = `calc(${COLUMNS} * ${keySize}px + ${(COLUMNS - 1) * GAP_REM + 2 * PADDING_REM}rem)`;

    return {ref, width, keySize, page, choosePage, selectedId, select};
}

/** The frequencies on a tab of the radio panel. */
export function stationsOnTab(stations: RadioStation[], tab: number): RadioStation[] {
    return stations.slice(tab * PER_TAB, (tab + 1) * PER_TAB);
}

export default RadioPage;
