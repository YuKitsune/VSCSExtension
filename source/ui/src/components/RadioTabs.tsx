import {useVscsStore} from "../lib/store.ts";
import type {RadioPanel} from "../pages/RadioPage.tsx";
import Button from "./Button.tsx";
import TabButton from "./TabButton.tsx";

// As many tabs as fit under the panel's two columns; with more, fewer beside the key that shows the next ones
const MAX_TABS = 3;
const TABS_BESIDE_KEY = 2;

// The radio panel's tabs: one, Radio, or one for each of its pages. The tab of a page that is not shown is blue while a
// frequency on it is receiving. With the pages full, a small Add key comes after the tabs, for the Add tile.
function RadioTabs({panel}: {panel: RadioPanel}) {
    const stations = useVscsStore(state => state.stations);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    const {page, pageCount, pageSize, choosePage} = panel;

    const hasNextKey = pageCount > MAX_TABS;
    const visible = hasNextKey ? TABS_BESIDE_KEY : MAX_TABS;
    // The tabs shown are always those around the chosen page: the key chooses the first page of the next ones
    const start = Math.floor(page / visible) * visible;
    const next = start + visible >= pageCount ? 0 : start + visible;
    const pages = Array.from({length: Math.min(visible, pageCount - start)}, (_, index) => start + index);
    const isReceiving = (first: number, count: number) =>
        stations.slice(first * pageSize, (first + count) * pageSize).some(s => s.receiving);
    const isReceivingOutOfSight = isReceiving(0, start) || isReceiving(start + visible, pageCount);

    return (
        <div className="h-full flex flex-row">
            {hasNextKey && (
                <Button
                    color={isReceivingOutOfSight ? "cornflower" : "gray"}
                    className="w-20 h-full mr-1 text-sm"
                    onClick={() => choosePage(next)}
                >
                    <p>
                        Radio
                        <br />
                        {next + 1 === pageCount ? pageCount : `${next + 1}-${Math.min(pageCount, next + visible)}`}
                    </p>
                </Button>
            )}
            {pages.map(p => (
                <TabButton
                    key={p}
                    label={pageCount === 1 ? "Radio" : `Radio ${p + 1}`}
                    active={p === page}
                    hidden={menuOpen}
                    isHighlighted={p !== page && isReceiving(p, 1)}
                    onClick={() => choosePage(p)}
                />
            ))}
            {panel.isFull && (
                <Button color="cyan" className="!w-12 h-full shrink-0 ml-1 text-3xl" onClick={() => panel.setIsAdding(true)}>
                    +
                </Button>
            )}
        </div>
    );
}

export default RadioTabs;
