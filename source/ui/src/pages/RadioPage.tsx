import {type RefObject, useEffect, useRef, useState} from "react";
import AddFrequencyDialog from "../components/AddFrequencyDialog.tsx";
import Button from "../components/Button.tsx";
import RadioKey from "../components/RadioKey.tsx";
import RemoveFrequencyDialog from "../components/RemoveFrequencyDialog.tsx";
import SplitFrequencyObject from "../components/SplitFrequencyObject.tsx";
import {useBlockedFlash} from "../lib/blink.ts";
import {useTxKey} from "../lib/tx-key.ts";
import {shownBlocked} from "../lib/features/alerts.ts";
import {radioKeyType} from "../lib/features/ui.ts";
import {removeStation, useVscsStore} from "../lib/store.ts";
import type {RadioKeyType, RadioStation} from "../lib/types.ts";

/** The most columns of keys on a page: past them, the frequencies go on to more pages. */
const MAX_COLUMNS = 3;

/** As many pages as there are tabs for. Once they are full, the Add tile goes. */
const MAX_PAGES = 5;

/**
 * The size of a key, the same whatever the window's size, in rem: square and larger than the direct access keys
 * (compact), or the vacs client's frequency object beside the direct access keys (full: SplitFrequencyObject's narrow).
 * Then the gaps between keys, and the space around them, in rem: as the direct access keys have.
 */
const KEY_SIZES_REM: Record<RadioKeyType, {width: number; height: number}> = {
    compact: {width: 7, height: 7},
    full: {width: 10, height: 6.188},
};
const GAP_REM = 0.375;
const PADDING_REM = 0.375;

/** A tab's width, in rem (TabButton's w-24): the panel is at least as wide as its tabs. */
const TAB_REM = 6;


/**
 * The radio panel: the chosen page's frequency keys, filled down each column and then on into the next, in the VSCS's
 * order, with the Add tile after the last one (useRadioPanel). The keys are the controller's choice (radioKeyType):
 * - compact: pressing a frequency's key opens its control window (FrequencyControl), and pressing it again closes it;
 *   holding it transmits on that frequency alone.
 * - full: each frequency has its Rx and Tx keys beside its name, and pressing the name offers to remove it.
 */
function RadioPage({panel}: {panel: RadioPanel}) {
    const stations = useVscsStore(state => state.stations);
    // A frequency where a station is blocking the controller flashes red
    const blockedFrequencies = useVscsStore(state => shownBlocked(state).frequencies);
    const flash = useBlockedFlash();
    const isObserver = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const [isAdding, setIsAdding] = useState(false);
    const [removing, setRemoving] = useState<RadioStation | undefined>();
    const transmitting = useVscsStore(state => state.transmitting);

    const shown = stationsOnPage(stations, panel, panel.page);
    const hasAddTile = panel.hasAddTile && panel.page === panel.pageCount - 1;

    return (
        <div className="relative w-full h-full overflow-hidden">
            <div
                className="w-min grid grid-flow-col"
                style={{
                    gridTemplateRows: `repeat(${panel.rows}, ${panel.keyHeight}px)`,
                    gridAutoColumns: `${panel.keyWidth}px`,
                    rowGap: `${GAP_REM}rem`,
                    columnGap: `${GAP_REM}rem`,
                    padding: `${PADDING_REM}rem`,
                }}
            >
                {shown.map(station =>
                    panel.keyType === "full" ? (
                        <SplitFrequencyObject
                            key={station.id}
                            station={station}
                            isTransmitting={transmitting}
                            isBlockedFlash={flash && blockedFrequencies.includes(station.frequency)}
                            layout="narrow"
                            onSelect={() => setRemoving(station)}
                        />
                    ) : (
                        <PanelRadioKey
                            key={station.id}
                            station={station}
                            isSelected={panel.selectedId === station.id}
                            isBlockedFlash={flash && blockedFrequencies.includes(station.frequency)}
                            isObserver={isObserver}
                            onClick={() => panel.select(panel.selectedId === station.id ? undefined : station.id)}
                        />
                    ),
                )}
                {hasAddTile && (
                    <Button
                        color="gray"
                        className="w-full h-full flex flex-col justify-center items-center"
                        onClick={() => setIsAdding(true)}
                    >
                        <p className="text-3xl leading-7">+</p>
                        <p>Add</p>
                    </Button>
                )}
            </div>
            {stations.length === 0 && !hasAddTile && (
                <div className="absolute inset-0 pointer-events-none flex justify-center items-center text-slate-600">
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

/**
 * A frequency's key on the panel: a click opens or closes its control window, and holding it (as a Tx key, useTxKey)
 * transmits on the frequency alone until let go.
 */
function PanelRadioKey(props: {
    station: RadioStation;
    isSelected: boolean;
    isBlockedFlash: boolean;
    isObserver: boolean;
    onClick: () => void;
}) {
    const tx = useTxKey(props.station, !props.isObserver, props.onClick);

    return (
        <RadioKey
            station={props.station}
            isSelected={props.isSelected || tx.isHeld}
            isBlockedFlash={props.isBlockedFlash}
            className="touch-none select-none"
            {...tx.handlers}
        />
    );
}

/**
 * A frequency's control window, beside the radio panel: the frequency, Rx and Tx as one larger key (holding Tx
 * transmits on it alone), and below it DEL, which removes the frequency, and X, which closes the window.
 */
export function FrequencyControl({panel}: {panel: RadioPanel}) {
    const station = useVscsStore(state => state.stations.find(s => s.id === panel.selectedId));
    const transmitting = useVscsStore(state => state.transmitting);
    const isBlocked = useVscsStore(
        state => station !== undefined && shownBlocked(state).frequencies.includes(station.frequency),
    );
    const flash = useBlockedFlash();

    // The frequency may be gone (removed, here or in vatSys): then there is no window
    if (station === undefined) return null;

    return (
        <div
            className="grid border-4 border-blue-700 bg-gray-400 rounded shadow-lg"
            style={{
                gridTemplateRows: `${panel.keyWidth}px ${Math.floor(panel.keyWidth / 2)}px`,
                gridTemplateColumns: `repeat(2, ${panel.keyWidth}px)`,
                padding: `${PADDING_REM}rem`,
            }}
        >
            {/* The frequency, Rx and Tx: one key, split as the vacs client's frequency object */}
            <div className="min-h-0 col-span-2">
                <SplitFrequencyObject
                    station={station}
                    isTransmitting={transmitting}
                    isBlockedFlash={flash && isBlocked}
                    layout="fill"
                />
            </div>
            <Button
                color="gray"
                className="w-full h-full"
                onClick={() => {
                    panel.select(undefined);
                    void removeStation(station);
                }}
            >
                DEL
            </Button>
            <Button
                color="gray"
                className="w-full h-full flex justify-center items-center"
                onClick={() => panel.select(undefined)}
            >
                {/* The X in a box, as a window's close key */}
                <span className="w-7 h-7 border-2 border-current flex justify-center items-center text-xl leading-none">
                    X
                </span>
            </Button>
        </div>
    );
}

export type RadioPanel = {
    /** For an element as high as the panel. */
    ref: RefObject<HTMLDivElement | null>;
    /** The panel's width, as CSS: as wide as its keys, or its tabs if they are wider. */
    width: string;
    /** The kind of key the panel has. */
    keyType: RadioKeyType;
    /** A key's size, in px: square while compact. */
    keyWidth: number;
    keyHeight: number;
    /** The rows of keys: as many as fit in the panel's height. */
    rows: number;
    /** How many items (the frequencies, and the Add tile) a page has room for. */
    pageSize: number;
    /** The page shown, from 0. */
    page: number;
    pageCount: number;
    choosePage: (page: number) => void;
    hasAddTile: boolean;
    /** The frequency whose control window is open, if any: only compact keys have one. */
    selectedId: string | undefined;
    select: (id: string | undefined) => void;
};

/**
 * The radio panel's layout, and the page and frequency chosen: as many rows of keys as fit in the height of the element
 * in ref, and as many columns as the items (the frequencies, and the Add tile) need, up to MAX_COLUMNS. The rest go on to
 * more pages, chosen by the panel's tabs, so the panel never pushes the direct access keys and the calls out of the
 * window.
 */
export function useRadioPanel(): RadioPanel {
    const stations = useVscsStore(state => state.stations);
    const ref = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);
    const [chosenPage, choosePage] = useState(0);
    const [chosenId, select] = useState<string | undefined>();
    const keyType = useVscsStore(radioKeyType);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const keyWidth = KEY_SIZES_REM[keyType].width * rem;
    const keyHeight = KEY_SIZES_REM[keyType].height * rem;
    const space = height - 2 * PADDING_REM * rem + GAP_REM * rem;
    const rows = height > 0 ? Math.max(1, Math.floor(space / (keyHeight + GAP_REM * rem))) : 4;
    const pageSize = MAX_COLUMNS * rows;
    const hasAddTile = stations.length < MAX_PAGES * pageSize;
    const items = hasAddTile ? stations.length + 1 : stations.length;
    const pageCount = Math.max(1, Math.ceil(items / pageSize));
    // Every page is as wide as the first, so the panel keeps its width as the pages change
    const columns = Math.max(1, Math.min(MAX_COLUMNS, Math.ceil(items / rows)));

    const keysWidth = columns * keyWidth + ((columns - 1) * GAP_REM + 2 * PADDING_REM) * rem;
    const tabsWidth = pageCount * TAB_REM * rem;
    const width = `${Math.max(keysWidth, tabsWidth)}px`;
    // The page chosen may be gone, as frequencies are removed or the window grows
    const page = Math.min(chosenPage, pageCount - 1);
    // A frequency window stays shut while the keys are full
    const selectedId = keyType === "compact" ? chosenId : undefined;

    return {
        ref,
        width,
        keyType,
        keyWidth,
        keyHeight,
        rows,
        pageSize,
        page,
        pageCount,
        choosePage,
        hasAddTile,
        selectedId,
        select,
    };
}

/** The frequencies on a page of the radio panel. */
export function stationsOnPage(stations: RadioStation[], panel: RadioPanel, page: number): RadioStation[] {
    return stations.slice(page * panel.pageSize, (page + 1) * panel.pageSize);
}

export default RadioPage;
