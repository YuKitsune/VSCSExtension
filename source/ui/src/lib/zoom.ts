import {useEffect} from "react";
import {isDesktopWindow, setError, useVscsStore} from "./store.ts";
import {transport} from "./transport.ts";

// Zoom and full screen. In the vatSys window (?desktop), the extension zooms the browser, keeps the zoom in its
// settings, and makes the window fill the screen, so the UI asks it to. Anywhere else, the UI zooms itself, as the
// vacs client does in a browser (hooks/zoom-hotkey-hook.ts), keeps the zoom in this browser, and uses the browser's
// full screen.

type ZoomChange = "increase" | "decrease" | "reset";

const ZOOM_STEP = 0.05;
const STORAGE_KEY = "vscs-zoom-level";

/**
 * Whether the full screen button makes sense. Not in an app on a Home Screen, which already fills the screen (and
 * where Safari would add its exit button over the UI), nor in a browser that cannot go full screen (an iPhone).
 */
export const canToggleFullscreen =
    isDesktopWindow ||
    (document.fullscreenEnabled === true &&
        !window.matchMedia("(display-mode: standalone)").matches &&
        (navigator as Navigator & {standalone?: boolean}).standalone !== true);

export const zoomIn =() => changeZoom("increase");
export const zoomOut = () => changeZoom("decrease");
export const resetZoom = () => changeZoom("reset");

async function changeZoom(change: ZoomChange) {
    if (isDesktopWindow) {
        try {
            await transport.invoke<number>("window_zoom", {change});
        } catch (e) {
            setError(e);
        }
        return;
    }

    const stored = localStorage.getItem(STORAGE_KEY);
    let zoom = stored !== null ? parseFloat(stored) : 1;
    switch (change) {
        case "increase":
            zoom += ZOOM_STEP;
            break;
        case "decrease":
            zoom = Math.max(zoom - ZOOM_STEP, ZOOM_STEP);
            break;
        case "reset":
            zoom = 1;
            break;
    }

    const value = zoom.toFixed(2);
    localStorage.setItem(STORAGE_KEY, value);
    document.documentElement.style.setProperty("zoom", value);
}

export async function toggleFullscreen() {
    const fullscreen = !useVscsStore.getState().fullscreen;
    try {
        if (isDesktopWindow) {
            const result = await transport.invoke<boolean>("window_set_fullscreen", {value: fullscreen});
            useVscsStore.setState({fullscreen: result});
        } else if (fullscreen) {
            await document.documentElement.requestFullscreen();
        } else if (document.fullscreenElement !== null) {
            await document.exitFullscreen();
        }
    } catch (e) {
        setError(e);
    }
}

/** In a browser: Ctrl +, Ctrl -, and Ctrl 0 zoom the UI, and the store follows the browser's full screen. */
export function useBrowserZoom() {
    useEffect(() => {
        // The vatSys window handles the keys itself, and tells the UI when it goes full screen
        if (isDesktopWindow) return;

        const stored = localStorage.getItem(STORAGE_KEY);
        if (stored !== null) {
            document.documentElement.style.setProperty("zoom", stored);
        }

        const onKeyDown = (event: KeyboardEvent) => {
            if (!(event.ctrlKey || event.metaKey)) return;

            let change: ZoomChange;
            if (event.key === "+" || event.key === "=" || event.code === "NumpadAdd") {
                change = "increase";
            } else if (event.key === "-" || event.code === "NumpadSubtract") {
                change = "decrease";
            } else if (event.key === "0" || event.code === "Digit0" || event.code === "Numpad0") {
                change = "reset";
            } else {
                return;
            }

            event.preventDefault();
            void changeZoom(change);
        };

        const onFullscreenChange = () => useVscsStore.setState({fullscreen: document.fullscreenElement !== null});

        document.addEventListener("keydown", onKeyDown);
        document.addEventListener("fullscreenchange", onFullscreenChange);
        return () => {
            document.removeEventListener("keydown", onKeyDown);
            document.removeEventListener("fullscreenchange", onFullscreenChange);
        };
    }, []);
}

/**
 * The vatSys window has no title bar, so pressing the top bar moves it. Buttons and the clock, which react to clicks,
 * and anything marked data-no-drag, do not move it. In a browser, it does nothing.
 */
export function startWindowDrag(event: {button: number; target: EventTarget}) {
    if (!isDesktopWindow || event.button !== 0) return;
    if (event.target instanceof Element && event.target.closest("button, [data-no-drag]") !== null) return;

    transport.invoke("window_drag").catch(setError);
}
