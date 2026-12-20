import {clsx} from "clsx";
import {useState} from "react";
import {chooseTab, useVscsStore} from "../lib/store.ts";
import {useActiveTab} from "../pages/PhonePage.tsx";
import Button from "./Button.tsx";

const VISIBLE_TABS = 4;

// The direct access tabs along the bottom, from the vacs client (components/ProfileTabs.tsx and ui/TabButton.tsx).
// Four show at a time; with more, a key before them shows the next four.
function DirectAccessTabs() {
    const tabs = useVscsStore(state => state.tabs);
    const menuOpen = useVscsStore(state => state.menu !== undefined);
    const active = useActiveTab();
    const [offset, setOffset] = useState(0);

    if (tabs.length === 0) return null;

    const start = offset < tabs.length ? offset : 0;
    const visible = tabs.slice(start, start + VISIBLE_TABS);
    const next = start + VISIBLE_TABS >= tabs.length ? 0 : start + VISIBLE_TABS;

    return (
        <div className="h-full flex flex-row">
            {tabs.length > VISIBLE_TABS && (
                <Button color="gray" className="w-20 h-full mr-1 text-sm" onClick={() => setOffset(next)}>
                    <p>
                        DA
                        <br />
                        {next + 1}-{Math.min(tabs.length, next + VISIBLE_TABS)}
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

// A tab reaches up into the page above it. The chosen one joins the page, unless a menu covers the page.
function TabButton(props: {label: string; active: boolean; hidden: boolean; onClick: () => void}) {
    const joined = props.active && !props.hidden;

    return (
        <div className="w-24 relative">
            <button
                className={clsx(
                    "absolute -top-[calc(0.5rem+2px)] h-[calc(100%+0.5rem+2px)] w-24 rounded-b-lg border-t-0 font-semibold leading-5",
                    "border-4 outline outline-2 outline-gray-700 -outline-offset-2 px-1.5 flex flex-col justify-center items-center",
                    joined
                        ? "border-transparent bg-gradient-to-t from-gray-300 to-[#B5BBC6]"
                        : "bg-gray-300 border-l-gray-100 border-r-gray-700 border-b-gray-700 active:border-r-gray-100 active:border-b-gray-100 active:border-t-gray-700 active:border-l-gray-700",
                )}
                disabled={joined}
                onClick={props.onClick}
            >
                {props.label.split(" ").map((word, index) => (
                    <p key={index} className="max-w-full truncate">
                        {word}
                    </p>
                ))}
            </button>
        </div>
    );
}

export default DirectAccessTabs;
