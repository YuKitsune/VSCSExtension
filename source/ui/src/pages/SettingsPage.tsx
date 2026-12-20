import {useState} from "react";
import CloseButton from "../components/CloseButton.tsx";
import TabButton from "../components/TabButton.tsx";
import AlertSettings from "../components/settings/AlertSettings.tsx";
import AudioSettings from "../components/settings/AudioSettings.tsx";
import DisplaySettings from "../components/settings/DisplaySettings.tsx";
import EffectsSettings from "../components/settings/EffectsSettings.tsx";
import PlayBackSettings from "../components/settings/PlayBackSettings.tsx";
import RemoteControlSettings from "../components/settings/RemoteControlSettings.tsx";
import {isDesktopWindow, useVscsStore} from "../lib/store.ts";

// Only this computer offers remote control: a device that scanned the code has no need of it, and turning on access
// from the network is for the computer running vatSys to decide.
const onThisComputer = isDesktopWindow || ["localhost", "127.0.0.1", "[::1]"].includes(window.location.hostname);

type SettingsTab = "audio" | "display" | "remote" | "playBack" | "alerts" | "effects";

/** Say Again's settings: shown only with Say Again. */
const SAY_AGAIN_TABS: {id: SettingsTab; label: string}[] = [
    {id: "playBack", label: "Play Back"},
    {id: "alerts", label: "Alerts"},
    {id: "effects", label: "Effects"},
];

const TABS: {id: SettingsTab; label: string}[] = [
    {id: "audio", label: "Audio"},
    {id: "display", label: "Display"},
    ...(onThisComputer ? [{id: "remote" as const, label: "Remote Control"}] : []),
];

// The settings menu, over the main area, styled as the vacs client's (pages/SettingsPage.tsx): a blue frame with the
// title, the chosen tab's settings on grey, and the tabs along the bottom (as the direct access tabs, joined to the
// page above them) with the close key on the right. With Say Again, its settings have three tabs of their own.
function SettingsPage() {
    const hasSayAgain = useVscsStore(state => state.sayAgainSettings !== undefined);
    const [chosen, setTab] = useState<SettingsTab>("audio");
    const tab = !hasSayAgain && SAY_AGAIN_TABS.some(t => t.id === chosen) ? "audio" : chosen;
    const tabs = hasSayAgain ? [...TABS, ...SAY_AGAIN_TABS] : TABS;

    return (
        <div className="h-full w-full bg-blue-700 px-2 pb-2 flex flex-col rounded-sm">
            <p className="w-full text-white bg-blue-700 font-semibold text-center">Settings</p>
            <div className="w-full grow min-h-0 rounded-b-sm bg-[#B5BBC6] flex flex-col overflow-hidden">
                <div className="relative z-10 w-full grow min-h-0 bg-[#B5BBC6] border-b-2 border-gray-700 overflow-auto">
                    {tab === "audio" ? (
                        <AudioSettings />
                    ) : tab === "display" ? (
                        <DisplaySettings />
                    ) : tab === "playBack" ? (
                        <PlayBackSettings />
                    ) : tab === "alerts" ? (
                        <AlertSettings />
                    ) : tab === "effects" ? (
                        <EffectsSettings />
                    ) : (
                        <RemoteControlSettings />
                    )}
                </div>
                <div className="h-20 w-full shrink-0 py-2 pl-1 pr-2 flex flex-row justify-between">
                    <div className="h-full flex flex-row">
                        {tabs.map(t => (
                            <TabButton
                                key={t.id}
                                label={t.label}
                                active={t.id === tab}
                                hidden={false}
                                onClick={() => setTab(t.id)}
                            />
                        ))}
                    </div>
                    <CloseButton />
                </div>
            </div>
        </div>
    );
}

export default SettingsPage;
