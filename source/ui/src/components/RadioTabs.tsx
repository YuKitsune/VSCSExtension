import {useVscsStore} from "../lib/store.ts";
import TabButton from "./TabButton.tsx";

// The radio panel's tabs. For now there is one, Radio, and it is always chosen.
function RadioTabs() {
    const menuOpen = useVscsStore(state => state.menu !== undefined);

    return (
        <div className="h-full flex flex-row">
            <TabButton label="Radio" active hidden={menuOpen} />
        </div>
    );
}

export default RadioTabs;
