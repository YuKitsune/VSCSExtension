import {useRef, useState} from "react";
import {chooseTab, useVscsStore} from "../lib/store.ts";
import {useActiveTab} from "../lib/keys.ts";
import {useSize} from "../lib/size.ts";
import Button from "./Button.tsx";
import TabButton from "./TabButton.tsx";

const MAX_VISIBLE_TABS = 4;

/** The narrowest a tab gets, and the key with its margin, in rem. */
const MIN_TAB_REM = 4;
const KEY_REM = 5.25;

// The direct access tabs along the bottom, from the vacs client (components/ProfileTabs.tsx and ui/TabButton.tsx).
// Four show at a time, or fewer when there is no room; with more, a key before them shows the next ones.
function DirectAccessTabs() {
    const tabs = useVscsStore(state => state.tabs);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    const active = useActiveTab();
    const [offset, setOffset] = useState(0);

    const ref = useRef<HTMLDivElement>(null);
    const {width} = useSize(ref);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    // How many tabs fit in this width. All, until it is measured.
    const fitting = (space: number) =>
        width > 0 ? Math.min(MAX_VISIBLE_TABS, Math.max(1, Math.floor(space / (MIN_TAB_REM * rem)))) : MAX_VISIBLE_TABS;
    const hasNextKey = tabs.length > fitting(width);
    const visibleCount = hasNextKey ? fitting(width - KEY_REM * rem) : tabs.length;

    const start = hasNextKey && offset < tabs.length ? offset : 0;
    const visible = tabs.slice(start, start + visibleCount);
    const next = start + visibleCount >= tabs.length ? 0 : start + visibleCount;

    return (
        <div ref={ref} className="h-full flex-1 min-w-0 flex flex-row">
            {hasNextKey && (
                <Button color="gray" className="w-20 shrink-0 h-full mr-1 text-sm" onClick={() => setOffset(next)}>
                    <p>
                        DA
                        <br />
                        {next + 1}-{Math.min(tabs.length, next + visibleCount)}
                    </p>
                </Button>
            )}
            {visible.map(tab => (
                <TabButton
                    key={tab.id}
                    label={tab.label}
                    active={tab.id === active?.id}
                    hidden={menuOpen}
                    onClick={() => chooseTab(tab.id)}
                />
            ))}
        </div>
    );
}

export default DirectAccessTabs;
