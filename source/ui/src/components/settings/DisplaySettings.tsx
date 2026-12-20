import {useEffect} from "react";
import {isDesktopWindow, useVscsStore} from "../../lib/store.ts";
import {transport} from "../../lib/transport.ts";
import {canToggleFullscreen, resetZoom, toggleFullscreen, zoomIn, zoomOut} from "../../lib/zoom.ts";
import Button from "../Button.tsx";
import SectionHeading from "./SectionHeading.tsx";

// The Display tab: the zoom, and beside it the window. In the vatSys window the zoom and full screen are the window's,
// kept by the extension, and it can be kept on top; in a browser they are this browser's own.
function DisplaySettings() {
    const zoom = useVscsStore(state => state.zoom);
    const fullscreen = useVscsStore(state => state.fullscreen);
    const alwaysOnTop = useVscsStore(state => state.alwaysOnTop);

    // The vatSys window keeps its zoom in the extension, so ask for it on opening
    useEffect(() => {
        if (!isDesktopWindow) return;
        transport
            .invoke<number>("window_get_zoom")
            .then(value => useVscsStore.setState({zoom: value}))
            .catch(() => {});
    }, []);

    return (
        <div className="h-full w-full flex flex-row">
            <div className="h-full flex flex-col">
                <SectionHeading>Zoom</SectionHeading>
                <div className="px-3 py-3 flex flex-row items-center gap-3 [&>button]:h-16">
                    <Button color="gray" className="w-16 text-2xl" title="Zoom out" onClick={() => void zoomOut()}>
                        −
                    </Button>
                    <p className="w-16 text-center text-lg font-semibold">{Math.round(zoom * 100)}%</p>
                    <Button color="gray" className="w-16 text-2xl" title="Zoom in" onClick={() => void zoomIn()}>
                        +
                    </Button>
                    <Button color="gray" className="w-20 text-sm" title="Reset zoom" onClick={() => void resetZoom()}>
                        <p>
                            Reset
                            <br />
                            Zoom
                        </p>
                    </Button>
                </div>
            </div>
            {(canToggleFullscreen || isDesktopWindow) && (
                <div className="h-full grow flex flex-col border-l-2 border-zinc-200">
                    <SectionHeading>Window</SectionHeading>
                    <div className="px-3 py-3 flex flex-row items-center gap-3 [&>button]:h-16 [&>button]:w-20">
                        {canToggleFullscreen && (
                            <Button
                                color={fullscreen ? "blue" : "cyan"}
                                className="text-sm"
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
                        {isDesktopWindow && (
                            <Button
                                color={alwaysOnTop ? "blue" : "cyan"}
                                className="text-sm"
                                title="Keep the VSCS above other windows"
                                onClick={() => void toggleAlwaysOnTop()}
                            >
                                <p>
                                    Always
                                    <br />
                                    on Top
                                </p>
                            </Button>
                        )}
                    </div>
                </div>
            )}
        </div>
    );
}

// The vatSys window's: kept by the extension, and told to every UI when it changes
async function toggleAlwaysOnTop() {
    try {
        const value = await transport.invoke<boolean>("window_set_always_on_top", {
            value: !useVscsStore.getState().alwaysOnTop,
        });
        useVscsStore.setState({alwaysOnTop: value});
    } catch {
        // The key stays as it was
    }
}

export default DisplaySettings;
