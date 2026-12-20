import NoSleep from "nosleep.js";
import {useEffect} from "react";
import {create} from "zustand";
import {isDesktopWindow} from "./store.ts";

/**
 * Whether the screen is kept on: held (by the Screen Wake Lock API, or by the silent video), waiting for a tap to start
 * the video, not needed (the vatSys window), or refused by the browser.
 */
export type WakeLockStatus = "held" | "video" | "needs-tap" | "not-needed" | "refused" | "released";

export const useWakeLockStatus = create<{status: WakeLockStatus}>()(() => ({
    status: isDesktopWindow ? "not-needed" : "released",
}));

const setStatus = (status: WakeLockStatus) => useWakeLockStatus.setState({status});

/**
 * Keeps the screen on while the VSCS is showing, so a tablet does not dim and lock. The vatSys window leaves the
 * computer's screen to Windows.
 *
 * Browsers only offer the Screen Wake Lock API to secure pages (HTTPS, or localhost). Other devices open the VSCS over
 * plain HTTP, so there it plays a tiny silent video on a loop instead, which a browser keeps the screen on for, as for
 * any video (NoSleep.js). A video only starts from a tap, so it starts on the first touch, and again on the next touch
 * if the browser stopped it while the page was hidden.
 */
export function useWakeLock() {
    useEffect(() => {
        if (isDesktopWindow) return;
        return window.isSecureContext && "wakeLock" in navigator ? holdWakeLock() : playSilentVideo();
    }, []);
}

// The Screen Wake Lock API. The browser lets go of the lock whenever the page is hidden, so take it again on showing.
function holdWakeLock() {
    let lock: WakeLockSentinel | null = null;
    let stopped = false;

    const request = async () => {
        if (document.visibilityState !== "visible" || (lock !== null && !lock.released)) return;
        try {
            lock = await navigator.wakeLock.request("screen");
            if (stopped) {
                void lock.release();
                return;
            }
            setStatus("held");
            lock.addEventListener("release", () => setStatus("released"));
        } catch {
            // As on low battery. The screen dims as usual.
            setStatus("refused");
        }
    };

    void request();
    document.addEventListener("visibilitychange", request);
    return () => {
        stopped = true;
        document.removeEventListener("visibilitychange", request);
        void lock?.release();
    };
}

// NoSleep.js plays its video when the page cannot have a wake lock, as here
function playSilentVideo() {
    const noSleep = new NoSleep();
    const gestures = ["pointerdown", "touchend", "click", "keydown"] as const;
    let stopped = false;

    const start = () => {
        if (stopped || noSleep.isEnabled) return;
        noSleep
            .enable()
            .then(() => {
                if (stopped) {
                    noSleep.disable();
                    return;
                }
                setStatus("video");
                gestures.forEach(g => document.removeEventListener(g, start, true));
            })
            .catch(() => setStatus("needs-tap"));
    };

    // The browser pauses the video while the page is hidden. Try again on showing; if that needs a tap, the next one.
    const onVisibilityChange = () => {
        if (document.visibilityState !== "visible") return;
        noSleep.disable();
        setStatus("needs-tap");
        gestures.forEach(g => document.addEventListener(g, start, true));
        start();
    };

    setStatus("needs-tap");
    gestures.forEach(g => document.addEventListener(g, start, true));
    document.addEventListener("visibilitychange", onVisibilityChange);
    return () => {
        stopped = true;
        gestures.forEach(g => document.removeEventListener(g, start, true));
        document.removeEventListener("visibilitychange", onVisibilityChange);
        noSleep.disable();
    };
}

/** What the settings page says about keeping the screen on. */
export const WAKE_LOCK_TEXT: Record<WakeLockStatus, string> = {
    "held": "On: the screen stays on while the VSCS is showing.",
    "video": "On: a silent video keeps the screen on while the VSCS is showing.",
    "needs-tap": "Starts on the next tap anywhere on the VSCS.",
    "not-needed": "Not used in the vatSys window.",
    "refused": "Off: the browser refused (low battery or power saving?).",
    "released": "Off: the browser let go. It is taken again when the page shows.",
};
