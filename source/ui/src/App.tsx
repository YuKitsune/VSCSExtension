import {useEffect} from "react";
import telephone from "./assets/telephone.svg";
import Button from "./components/Button.tsx";
import CallQueue from "./components/CallQueue.tsx";
import Clock from "./components/Clock.tsx";
import DirectAccessTabs from "./components/DirectAccessTabs.tsx";
import FilterTabs from "./components/FilterTabs.tsx";
import FunctionKeys from "./components/FunctionKeys.tsx";
import InfoGrid from "./components/InfoGrid.tsx";
import MainPageContainer from "./components/MainPageContainer.tsx";
import RadioTabs from "./components/RadioTabs.tsx";
import {
    closeMenu,
    connectToExtension,
    hangUpAll,
    openMenu,
    stopPlayback,
    useVscsStore,
} from "./lib/store.ts";
import {useWakeLock} from "./lib/wake-lock.ts";
import {useBrowserZoom} from "./lib/zoom.ts";
import MiniPage from "./pages/MiniPage.tsx";
import KeyPage from "./pages/KeyPage.tsx";
import PlaybackPage from "./pages/PlaybackPage.tsx";
import RadioPage, {FrequencyControl, useRadioPanel} from "./pages/RadioPage.tsx";
import SettingsPage from "./pages/SettingsPage.tsx";
import TelephonePage from "./pages/TelephonePage.tsx";

// The whole VSCS, or in mini mode one key. Either way, the same link to the extension.
function App() {
    const mini = useVscsStore(state => state.mini);

    useEffect(() => connectToExtension(), []);
    useBrowserZoom();
    useWakeLock();

    return mini ? <MiniPage /> : <Vscs />;
}

// The layout of the vacs client's main window (App.tsx), with its tabbed profile layout: the radio panel on the left
// and the direct access keys beside it, each with its tabs along the bottom, the filters down the right of the keys,
// and the calls on the far right. Everything stands a little in from the window's edges, as on the real console's
// screen. A frequency's control window opens beside the radio panel, over the direct access keys.
function Vscs() {
    const menu = useVscsStore(state => state.menu);
    // A call is being replayed, from the SAY AGAIN key or PLAY BACK (playing or paused)
    const playing = useVscsStore(state => state.playback?.playing != null);
    const radio = useRadioPanel();

    return (
        <div className="h-full p-1 flex flex-col">
            <div className="w-full h-8 shrink-0 bg-gray-300 flex flex-row border border-gray-700 rounded-md overflow-hidden">
                <Clock />
                <InfoGrid />
            </div>
            <div className="w-full flex-1 min-h-0 flex flex-col">
                {/* Top Button Row */}
                {/* The radio panel lines up with it */}
                <FunctionKeys rowRef={radio.topRowRef} />
                {/* The panels. Their height sets the radio panel's columns. */}
                <div ref={radio.ref} className="relative flex flex-row w-full h-[calc(100%-10rem)] gap-1">
                    <MainPageContainer width={radio.width}>
                        <RadioPage panel={radio} />
                    </MainPageContainer>
                    <MainPageContainer>
                        <KeyPage />
                    </MainPageContainer>
                    <FilterTabs />
                    {/* Right Button Row */}
                    <div className="w-[5.5rem] h-full shrink-0 pl-2 pb-6 flex flex-col justify-between overflow-hidden">
                        <Button
                            color={menu === "telephone" ? "selected" : "cyan"}
                            className="w-full h-16 shrink-0 flex justify-center items-center"
                            onClick={() => (menu === "telephone" ? closeMenu() : openMenu("telephone"))}
                        >
                            <img src={telephone} alt="Telephone" className="h-[4.5rem] w-[4.5rem]" draggable={false} />
                        </Button>
                        <CallQueue />
                    </div>
                    {radio.selectedId !== undefined && (
                        <div className="absolute top-0 z-20" style={{left: `calc(${radio.width} + 0.25rem)`}}>
                            <FrequencyControl panel={radio} />
                        </div>
                    )}
                    {/* A menu covers the panels and their filters, as in the vacs client */}
                    {(menu === "settings" || menu === "telephone") && (
                        <div className="absolute inset-y-0 left-0 right-[5.75rem] z-30 flex">
                            {menu === "settings" ? <SettingsPage /> : <TelephonePage />}
                        </div>
                    )}
                    {/* PLAY BACK is a window over the panels, which stay usable around it */}
                    {menu === "playback" && (
                        <div className="absolute inset-y-0 left-0 right-[5.75rem] z-30 flex justify-center items-start pointer-events-none">
                            <div className="w-[46rem] max-w-full h-[36rem] max-h-full flex pointer-events-auto shadow-lg">
                                <PlaybackPage />
                            </div>
                        </div>
                    )}
                </div>
                {/* Bottom Row: each panel's tabs under it, then END under the filters and the calls */}
                <div className="h-20 w-full pt-2 flex flex-row gap-1">
                    <div className="h-full shrink-0" style={{width: radio.width}}>
                        <RadioTabs panel={radio} />
                    </div>
                    <div className="h-full flex-1 min-w-0 pr-2 flex flex-row justify-between gap-3">
                        {/* The PTT button (PttButton) is not shown, for now */}
                        <DirectAccessTabs />
                    </div>
                    <div className="h-full w-[12.25rem] shrink-0 flex">
                        {/* As in the vacs client, END closes the telephone page first. Either way, it stops playback. */}
                        <Button
                            color="cyan"
                            className="text-xl w-full"
                            onClick={() => {
                                if (playing) void stopPlayback();
                                if (menu === "telephone") closeMenu();
                                else void hangUpAll();
                            }}
                        >
                            END
                        </Button>
                    </div>
                </div>
            </div>
        </div>
    );
}

export default App;
