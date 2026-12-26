import {useVscsStore} from "../lib/store.ts";
import {RADIO_TABS, type RadioPanel, stationsOnTab} from "../pages/RadioPage.tsx";
import TabButton from "./TabButton.tsx";

// The radio panel's fixed tabs, one for each page of frequencies. The tab of a page that is not shown is blue while a
// frequency on it is receiving.
function RadioTabs({panel}: {panel: RadioPanel}) {
    const stations = useVscsStore(state => state.stations);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    const {page, choosePage} = panel;
    const isReceiving = (tab: number) => stationsOnTab(stations, tab).some(s => s.receiving);

    return (
        <div className="h-full flex flex-row">
            {Array.from({length: RADIO_TABS}, (_, tab) => (
                <TabButton
                    key={tab}
                    label={`FREQ ${tab + 1}`}
                    active={tab === page}
                    hidden={menuOpen}
                    isHighlighted={tab !== page && isReceiving(tab)}
                    onClick={() => choosePage(tab)}
                />
            ))}
        </div>
    );
}

export default RadioTabs;
