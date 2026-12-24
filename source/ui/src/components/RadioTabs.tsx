import {useVscsStore} from "../lib/store.ts";
import type {RadioPanel} from "../pages/RadioPage.tsx";
import TabButton from "./TabButton.tsx";

// The radio panel's tabs: one, Radio, or one for each of its pages. The tab of a page that is not shown is blue while a
// frequency on it is receiving.
function RadioTabs({panel}: {panel: RadioPanel}) {
    const stations = useVscsStore(state => state.stations);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    const {page, pageCount, pageSize, choosePage} = panel;
    const isReceiving = (p: number) => stations.slice(p * pageSize, (p + 1) * pageSize).some(s => s.receiving);

    return (
        <div className="h-full flex flex-row">
            {Array.from({length: pageCount}, (_, p) => (
                <TabButton
                    key={p}
                    label={pageCount === 1 ? "Radio" : `Radio ${p + 1}`}
                    active={p === page}
                    hidden={menuOpen}
                    isHighlighted={p !== page && isReceiving(p)}
                    onClick={() => choosePage(p)}
                />
            ))}
        </div>
    );
}

export default RadioTabs;
