import {clsx} from "clsx";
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
import PttButton from "./components/PttButton.tsx";
import RadioTabs from "./components/RadioTabs.tsx";
import {
    closeMenu,
    connectToExtension,
    hangUpAll,
    isDesktopWindow,
    openMenu,
    setCrossCoupled,
    stopPlayback,
    useVscsStore,
} from "./lib/store.ts";
import {useWakeLock} from "./lib/wake-lock.ts";
import {useBrowserZoom} from "./lib/zoom.ts";
import PhonePage from "./pages/PhonePage.tsx";
import PlaybackPage from "./pages/PlaybackPage.tsx";
import RadioPage, {useRadioPanelWidth} from "./pages/RadioPage.tsx";
import SettingsPage from "./pages/SettingsPage.tsx";
import TelephonePage from "./pages/TelephonePage.tsx";

// The layout of the vacs client's main window (App.tsx), with its tabbed profile layout: the radio panel on the left
// and the direct access keys beside it, each with its tabs along the bottom, the filters down the right of the keys,
// and the calls on the far right.
function App() {
    const menu = useVscsStore(state => state.menu);
    // A call is being replayed, from the SAY AGAIN key or PLAY BACK (playing or paused)
    const playing = useVscsStore(state => state.playback?.playing != null);
    const radio = useRadioPanelWidth();

    useEffect(() => connectToExtension(), []);
    useBrowserZoom();
    useWakeLock();

    return (
        <div className="h-full flex flex-col">
            <div className="w-full h-8 bg-gray-300 flex flex-row border-gray-700 border-b">
                <Clock />
                <InfoGrid />
            </div>
            <div className="w-full h-[calc(100%-2rem)] flex flex-col">
                {/* Top Button Row */}
                <FunctionKeys />
                {/* The panels. Their height sets the radio panel's columns. */}
                <div ref={radio.ref} className="relative flex flex-row w-full h-[calc(100%-10rem)] pl-1 gap-1">
                    <MainPageContainer width={radio.width}>
                        <RadioPage split />
                    </MainPageContainer>
                    <MainPageContainer>
                        <PhonePage />
                    </MainPageContainer>
                    <FilterTabs />
                    {/* Right Button Row */}
                    <div className="w-24 h-full shrink-0 px-2 pb-6 flex flex-col justify-between overflow-hidden">
                        <Button
                            color={menu === "telephone" ? "blue" : "cyan"}
                            className="h-16 shrink-0 flex justify-center items-center"
                            title="Telephone: the directory and the call list"
                            onClick={() => (menu === "telephone" ? closeMenu() : openMenu("telephone"))}
                        >
                            <img src={telephone} alt="Telephone" className="h-[4.5rem] w-[4.5rem]" draggable={false} />
                        </Button>
                        <CallQueue />
                    </div>
                    {/* A menu covers the panels and their filters, as in the vacs client */}
                    {(menu === "settings" || menu === "telephone") && (
                        <div className="absolute inset-y-0 left-1 right-[6.25rem] z-30 flex">
                            {menu === "settings" ? <SettingsPage /> : <TelephonePage />}
                        </div>
                    )}
                    {/* PLAY BACK is a window over the panels, which stay usable around it */}
                    {menu === "playback" && (
                        <div className="absolute inset-y-0 left-1 right-[6.25rem] z-30 flex justify-center items-start pointer-events-none">
                            <div className="w-[46rem] max-w-full h-[36rem] max-h-full flex pointer-events-auto shadow-lg">
                                <PlaybackPage />
                            </div>
                        </div>
                    )}
                </div>
                {/* Bottom Row: each panel's tabs under it, then END under the filters and the calls */}
                <div className="h-20 w-full py-2 pl-1 flex flex-row gap-1">
                    <div className="h-full shrink-0" style={{width: radio.width}}>
                        <RadioTabs />
                    </div>
                    <div className="h-full flex-1 min-w-0 pr-2 flex flex-row justify-between gap-3">
                        <DirectAccessTabs />
                        <div className="h-full flex flex-row gap-3">
                            <CplButton />
                            {/* In the vatSys window, the PTT key is to hand: the button is for browsers on other devices. */}
                            {!isDesktopWindow && <PttButton />}
                        </div>
                    </div>
                    <div className="h-full w-[12.25rem] shrink-0 pr-2 flex">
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

// Cross-coupling: the frequencies with TX on are joined, so what is said on one goes out on all of them. On by default.
// Blue while on, as the vacs client shows a key that is turned on.
function CplButton() {
    const crossCoupled = useVscsStore(state => state.crossCoupled);
    const linked = useVscsStore(state => state.linked);

    return (
        <Button
            color={crossCoupled ? "blue" : "cyan"}
            className={clsx("text-lg", !linked && "text-gray-500")}
            disabled={!linked}
            title={
                crossCoupled
                    ? "Cross-coupling is on: press to turn it off"
                    : "Cross-coupling is off: press to turn it on"
            }
            onClick={() => void setCrossCoupled(!crossCoupled)}
        >
            CPL
        </Button>
    );
}

export default App;
