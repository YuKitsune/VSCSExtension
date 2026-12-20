import {FILTERS} from "../lib/filters.ts";
import {chooseFilter, useVscsStore} from "../lib/store.ts";
import TabButton from "./TabButton.tsx";

// The filters down the right of the direct access keys: every key (ALL), or only those of en route (ENR), terminal
// (TCU) or aerodrome (AD) positions, or of ATISes. They join the keys' page as its tabs do.
function FilterTabs() {
    const filter = useVscsStore(state => state.filter);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    const hasTabs = useVscsStore(state => state.tabs.length > 0);

    if (!hasTabs) return <div className="w-24 shrink-0" />;

    return (
        <div className="w-24 h-full shrink-0 py-3 flex flex-col">
            {FILTERS.map(f => (
                <TabButton
                    key={f.id}
                    label={f.label}
                    side="right"
                    active={f.id === filter}
                    hidden={menuOpen}
                    onClick={() => chooseFilter(f.id)}
                />
            ))}
        </div>
    );
}

export default FilterTabs;
