import {FILTERS} from "../lib/filters.ts";
import {chooseFilter, useVscsStore} from "../lib/store.ts";
import {isAtisMonitor} from "../lib/types.ts";
import TabButton from "./TabButton.tsx";

// The filters down the right of the direct access keys: every key (ALL), or only those of en route (ENR), terminal
// (TCU) or aerodrome (AD) positions, or of ATISes (with every ATIS's key, which shows only there). They join the keys'
// page as its tabs do.
function FilterTabs() {
    const filter = useVscsStore(state => state.filter);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    // The ATISes' keys are on no tab, so they need the filters even when there are no lines
    const hasKeys = useVscsStore(state => state.tabs.length > 0 || state.lines.some(isAtisMonitor));

    if (!hasKeys) return <div className="w-24 shrink-0" />;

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
