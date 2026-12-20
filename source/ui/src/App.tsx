import {clsx} from "clsx";
import {useEffect} from "react";
import telephone from "./assets/telephone.svg";
import Button from "./components/Button.tsx";
import CallQueue from "./components/CallQueue.tsx";
import DirectAccessTabs from "./components/DirectAccessTabs.tsx";
import MainPageContainer from "./components/MainPageContainer.tsx";
import PttButton from "./components/PttButton.tsx";
import Clock from "./components/Clock.tsx";
import FunctionKeys from "./components/FunctionKeys.tsx";
import InfoGrid from "./components/InfoGrid.tsx";
import {useBlink} from "./lib/blink.ts";
import {getCallStateColors} from "./lib/call-state-colors.ts";
import {connectToExtension, goToPage, hangUpAll, setCrossCoupled, useVscsStore} from "./lib/store.ts";
import {useWakeLock} from "./lib/wake-lock.ts";
import {useBrowserZoom} from "./lib/zoom.ts";
import PhonePage from "./pages/PhonePage.tsx";
import SplitPage from "./pages/SplitPage.tsx";
import SettingsPage from "./pages/SettingsPage.tsx";

// The layout of the vacs client's main window (App.tsx), with its untabbed profile layout.
function App() {
    const page = useVscsStore(state => state.page);
    const menu = useVscsStore(state => state.menu);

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
                <div className="flex flex-row w-full h-[calc(100%-10rem)] pl-1">
                    {/* Main Area */}
                    <div className="relative h-full w-[calc(100%-6rem)] shrink-0 rounded-sm flex flex-row">
                        {menu === "settings" ? (
                            <SettingsPage />
                        ) : page === "split" ? (
                            <SplitPage />
                        ) : (
                            <MainPageContainer>
                                <PhonePage />
                            </MainPageContainer>
                        )}
                    </div>
                    {/* Right Button Row */}
                    <div className="w-24 h-full px-2 pb-6 flex flex-col justify-between">
                        <Button
                            color={page === "phone" ? "blue" : "cyan"}
                            className="h-16 shrink-0 flex justify-center items-center"
                            onClick={() => goToPage("phone")}
                        >
                            <img src={telephone} alt="Telephone" className="h-[4.5rem] w-[4.5rem]" draggable={false} />
                        </Button>
                        <CallQueue />
                    </div>
                </div>
                {/* Bottom Button Row */}
                <div className="h-20 w-full p-2 pl-4 flex flex-row justify-between">
                    <div className="h-full flex flex-row gap-3">
                        <RadioButton />
                        <CplButton />
                        <PhoneButton />
                        <PttButton />
                    </div>
                    <div className="h-full flex flex-row gap-5">
                        <DirectAccessTabs />
                        <Button color="cyan" className="text-xl w-44 px-10" onClick={() => void hangUpAll()}>
                            END
                        </Button>
                    </div>
                </div>
            </div>
        </div>
    );
}

// From the vacs client (components/ui/RadioButton.tsx): its colour shows the radio's state. As there, it goes to the
// split page, where the frequencies are.
function RadioButton() {
    const stations = useVscsStore(state => state.stations);
    const transmitting = useVscsStore(state => state.transmitting);
    // Reachable without frequencies too, so the first one can be added there
    const linked = useVscsStore(state => state.linked);

    const receivingAny = stations.some(s => s.receive);
    const color = transmitting || stations.some(s => s.receiving) ? "cornflower" : receivingAny ? "emerald" : "gray";

    return (
        <Button
            color={color}
            disabled={!linked}
            className={clsx("text-lg w-36", !linked && "text-gray-500")}
            onClick={() => goToPage("split")}
        >
            Radio
        </Button>
    );
}

// From the vacs client (components/ui/PhoneButton.tsx): its colour shows the state of the calls.
function PhoneButton() {
    const blink = useBlink();
    const lines = useVscsStore(state => state.lines);

    const {color, highlight} = getCallStateColors({
        inCall: lines.some(l => l.state === "connected"),
        isCalling: lines.some(l => l.state === "incoming"),
        beingCalled: lines.some(l => l.state === "outgoing"),
        isRejected: false,
        isError: false,
        prio: lines.some(l => l.type === "hotline" && l.state !== "idle"),
        blink,
    });

    return (
        <Button
            color={color}
            highlight={highlight}
            className="min-h-16 text-lg w-36"
            onClick={() => goToPage("phone")}
        >
            Phone
        </Button>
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
            title={crossCoupled ? "Cross-coupling is on: press to turn it off" : "Cross-coupling is off: press to turn it on"}
            onClick={() => void setCrossCoupled(!crossCoupled)}
        >
            CPL
        </Button>
    );
}

export default App;
