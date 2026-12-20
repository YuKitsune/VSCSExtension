import {type ReactNode, useEffect, useState} from "react";
import Button from "../components/Button.tsx";
import CloseButton from "../components/CloseButton.tsx";
import RemoteAccessDialog from "../components/RemoteAccessDialog.tsx";
import {isDesktopWindow, useVscsStore} from "../lib/store.ts";
import {transport} from "../lib/transport.ts";
import {WAKE_LOCK_TEXT, useWakeLockStatus} from "../lib/wake-lock.ts";
import {canToggleFullscreen, resetZoom, toggleFullscreen, zoomIn, zoomOut} from "../lib/zoom.ts";

// Only this computer offers the QR code: a device that scanned it has no need of it, and turning on access from the
// network is for the computer running vatSys to decide.
const onThisComputer = isDesktopWindow || ["localhost", "127.0.0.1", "[::1]"].includes(window.location.hostname);

// The settings menu, over the main area, styled as the vacs client's (pages/SettingsPage.tsx): a blue frame with the
// title, sections with headings on grey, and the keys along the bottom. In the vatSys window the zoom and full screen
// are the window's, kept by the extension; in a browser they are this browser's own.
function SettingsPage() {
    const zoom = useVscsStore(state => state.zoom);
    const fullscreen = useVscsStore(state => state.fullscreen);
    const wakeLock = useWakeLockStatus(state => state.status);
    const [showQrCode, setShowQrCode] = useState(false);

    // Ctrl +, Ctrl -, and Ctrl 0 in the vatSys window zoom it without the UI, so ask for the zoom on opening
    useEffect(() => {
        if (!isDesktopWindow) return;
        transport
            .invoke<number>("window_get_zoom")
            .then(value => useVscsStore.setState({zoom: value}))
            .catch(() => {});
    }, []);

    return (
        <div className="h-full w-full bg-blue-700 px-2 pb-2 flex flex-col rounded-sm">
            <p className="w-full text-white bg-blue-700 font-semibold text-center">Settings</p>
            <div className="w-full grow min-h-0 rounded-b-sm bg-[#B5BBC6] flex flex-col overflow-hidden">
                <div className="w-full grow border-b-2 border-zinc-200 flex flex-row">
                    <div className="h-full grow flex flex-col border-r-2 border-zinc-200">
                        <SectionHeading>Display</SectionHeading>
                        <div className="px-3 py-3 flex flex-col gap-3">
                            <div className="flex flex-row items-center gap-3 [&>button]:h-16">
                                <Button
                                    color="gray"
                                    className="w-16 text-2xl"
                                    title="Zoom out (Ctrl -)"
                                    onClick={() => void zoomOut()}
                                >
                                    −
                                </Button>
                                <p className="w-16 text-center text-lg font-semibold">{Math.round(zoom * 100)}%</p>
                                <Button
                                    color="gray"
                                    className="w-16 text-2xl"
                                    title="Zoom in (Ctrl +)"
                                    onClick={() => void zoomIn()}
                                >
                                    +
                                </Button>
                                <Button
                                    color="gray"
                                    className="w-20 text-sm"
                                    title="Reset zoom (Ctrl 0)"
                                    onClick={() => void resetZoom()}
                                >
                                    <p>
                                        Reset
                                        <br />
                                        Zoom
                                    </p>
                                </Button>
                                {canToggleFullscreen && (
                                    <Button
                                        color={fullscreen ? "blue" : "cyan"}
                                        className="w-20 text-sm"
                                        title="F11"
                                        onClick={() => void toggleFullscreen()}
                                    >
                                        <p>
                                            Full
                                            <br />
                                            Screen
                                        </p>
                                    </Button>
                                )}
                            </div>
                            <p className="text-sm">Ctrl +, Ctrl - and Ctrl 0 zoom too.</p>
                        </div>
                    </div>
                    <div className="h-full grow flex flex-col">
                        <SectionHeading>Other devices</SectionHeading>
                        <div className="px-3 py-3 flex flex-col gap-3">
                            {onThisComputer ? (
                                <>
                                    <Button
                                        color={showQrCode ? "blue" : "gray"}
                                        className="h-16 w-32 text-sm"
                                        onClick={() => setShowQrCode(true)}
                                    >
                                        <p>
                                            Open on
                                            <br />
                                            another device
                                        </p>
                                    </Button>
                                    <p className="text-sm">Shows a QR code to open the VSCS on a tablet.</p>
                                </>
                            ) : (
                                <>
                                    <p className="font-semibold uppercase">Keep the screen on</p>
                                    <p className="text-sm">{WAKE_LOCK_TEXT[wakeLock]}</p>
                                </>
                            )}
                        </div>
                    </div>
                </div>
                <div className="h-20 w-full shrink-0 flex flex-row gap-2 justify-end p-2">
                    <CloseButton />
                </div>
            </div>
            {showQrCode && <RemoteAccessDialog onClose={() => setShowQrCode(false)} />}
        </div>
    );
}

function SectionHeading({children}: {children: ReactNode}) {
    return <p className="w-full text-center border-b-2 border-zinc-200 uppercase font-semibold">{children}</p>;
}

export default SettingsPage;
