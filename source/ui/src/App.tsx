import {clsx} from "clsx";
import {useEffect} from "react";
import telephone from "./assets/telephone.svg";
import Button from "./components/Button.tsx";
import CallQueue from "./components/CallQueue.tsx";
import Clock from "./components/Clock.tsx";
import FunctionKeys from "./components/FunctionKeys.tsx";
import InfoGrid from "./components/InfoGrid.tsx";
import ResizeEdges from "./components/ResizeEdges.tsx";
import ViewButtons from "./components/ViewButtons.tsx";
import {useBlink} from "./lib/blink.ts";
import {getCallStateColors} from "./lib/call-state-colors.ts";
import {connectToExtension, goToPage, hangUpAll, isDesktopWindow, useVscsStore} from "./lib/store.ts";
import {useWakeLock} from "./lib/wake-lock.ts";
import {startWindowDrag, useBrowserZoom} from "./lib/zoom.ts";
import PhonePage from "./pages/PhonePage.tsx";
import RadioPage from "./pages/RadioPage.tsx";

// The layout of the vacs client's main window (App.tsx), with its untabbed profile layout.
function App() {
    const page = useVscsStore(state => state.page);

    useEffect(() => connectToExtension(), []);
    useBrowserZoom();
    useWakeLock();

    return (
        <div className="h-full flex flex-col">
            <ResizeEdges />
            {/* The vatSys window has no title bar: pressing here moves it */}
            <div
                className={clsx(
                    "w-full h-12 bg-gray-300 flex flex-row border-gray-700 border-b",
                    isDesktopWindow && "cursor-move",
                )}
                onMouseDown={startWindowDrag}
            >
                <Clock />
                <InfoGrid />
                <ViewButtons />
            </div>
            <div className="w-full h-[calc(100%-3rem)] flex flex-col">
                {/* Top Button Row */}
                <FunctionKeys />
                <div className="flex flex-row w-full h-[calc(100%-10rem)] pl-1">
                    {/* Main Area */}
                    <div className="relative h-full w-[calc(100%-6rem)] shrink-0 rounded-sm flex flex-row">
                        {page === "radio" ? <RadioPage /> : <PhonePage />}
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
                        <Button color="cyan" className="text-lg text-gray-500" disabled>
                            CPL
                        </Button>
                        <Button color="cyan" className="text-lg w-[11.5rem]" disabled>
                            <p>
                                RADIO
                                <br />
                                PRIO
                            </p>
                        </Button>
                        <PhoneButton />
                    </div>
                    <div className="h-full flex flex-row gap-5">
                        <Button
                            color="cyan"
                            className="text-xl w-44 px-10"
                            onClick={() => {
                                goToPage("phone");
                                void hangUpAll();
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

// From the vacs client (components/ui/RadioButton.tsx): its colour shows the radio's state.
function RadioButton() {
    const stations = useVscsStore(state => state.stations);
    const transmitting = useVscsStore(state => state.transmitting);

    const receivingAny = stations.some(s => s.receive);
    const color = transmitting || stations.some(s => s.receiving) ? "cornflower" : receivingAny ? "emerald" : "gray";

    return (
        <Button
            color={color}
            disabled={stations.length === 0}
            className={clsx("text-lg w-[11.5rem]", stations.length === 0 && "text-gray-500")}
            onClick={() => goToPage("radio")}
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
            className="min-h-16 text-lg w-[11.5rem]"
            onClick={() => goToPage("phone")}
        >
            Phone
        </Button>
    );
}

export default App;
