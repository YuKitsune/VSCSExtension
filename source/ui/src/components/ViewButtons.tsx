import {type ReactNode, useState} from "react";
import {isDesktopWindow, useVscsStore} from "../lib/store.ts";
import {canToggleFullscreen, resetZoom, toggleFullscreen, zoomIn, zoomOut} from "../lib/zoom.ts";
import Button from "./Button.tsx";
import RemoteAccessDialog from "./RemoteAccessDialog.tsx";

// Only this computer offers the QR code: a device that scanned it has no need of it, and turning on access from the
// network asks for permission on this computer.
const onThisComputer =
    isDesktopWindow || ["localhost", "127.0.0.1", "[::1]"].includes(window.location.hostname);

// The QR code for other devices, zoom, and full screen, at the right of the top bar. Full screen is blue while it is
// on, as in the vacs client's settings (Full Screen).
function ViewButtons() {
    const fullscreen = useVscsStore(state => state.fullscreen);
    const [showQrCode, setShowQrCode] = useState(false);

    return (
        <div className="h-full shrink-0 flex flex-row gap-1 p-1 bg-gray-300 border-l border-gray-700">
            {onThisComputer && (
                <ViewButton title="Open on another device" active={showQrCode} onClick={() => setShowQrCode(true)}>
                    <Icon>
                        <path d="M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3z" />
                        <path d="M14 14h3v3h-3zM18 18h3v3h-3zM14 20v1M20 14h1" />
                    </Icon>
                </ViewButton>
            )}
            {showQrCode && <RemoteAccessDialog onClose={() => setShowQrCode(false)} />}
            <ViewButton title="Zoom out (Ctrl -)" onClick={zoomOut}>
                <Magnifier>
                    <path d="M7 10h6" />
                </Magnifier>
            </ViewButton>
            <ViewButton title="Reset zoom (Ctrl 0)" onClick={resetZoom}>
                <span className="text-sm font-bold leading-none">1:1</span>
            </ViewButton>
            <ViewButton title="Zoom in (Ctrl +)" onClick={zoomIn}>
                <Magnifier>
                    <path d="M7 10h6M10 7v6" />
                </Magnifier>
            </ViewButton>
            {canToggleFullscreen && (
                <ViewButton
                    title={fullscreen ? "Leave full screen (F11)" : "Full screen (F11)"}
                    active={fullscreen}
                    onClick={toggleFullscreen}
                >
                    <Icon>
                        {fullscreen ? (
                            <path d="M8 3v5H3M16 3v5h5M8 21v-5H3M16 21v-5h5" />
                        ) : (
                            <path d="M3 8V3h5M21 8V3h-5M3 16v5h5M21 16v5h-5" />
                        )}
                    </Icon>
                </ViewButton>
            )}
        </div>
    );
}

function ViewButton(props: {title: string; active?: boolean; onClick: () => void; children: ReactNode}) {
    return (
        <Button
            color={props.active ? "blue" : "cyan"}
            className="h-full w-10 shrink-0 flex justify-center items-center"
            title={props.title}
            onClick={() => void props.onClick()}
        >
            {props.children}
        </Button>
    );
}

function Icon(props: {children: ReactNode}) {
    return (
        <svg
            viewBox="0 0 24 24"
            className="h-6 w-6"
            fill="none"
            stroke="currentColor"
            strokeWidth={2.5}
            strokeLinecap="round"
            strokeLinejoin="round"
        >
            {props.children}
        </svg>
    );
}

function Magnifier(props: {children: ReactNode}) {
    return (
        <Icon>
            <circle cx="10" cy="10" r="6.5" />
            <path d="M15 15l6 6" />
            {props.children}
        </Icon>
    );
}

export default ViewButtons;
