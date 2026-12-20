import {useEffect} from "react";
import {isDesktopWindow} from "./store.ts";

/**
 * Keeps the screen on while the VSCS is showing, with the Screen Wake Lock API, so a tablet does not dim and lock.
 *
 * Browsers only offer the API to secure pages (HTTPS, or localhost), so over plain HTTP from another device it is not
 * there, and this does nothing. The browser lets go of the lock whenever the page is hidden, so it is taken again
 * when the page shows. The vatSys window leaves the computer's screen to Windows.
 */
export function useWakeLock() {
    useEffect(() => {
        if (isDesktopWindow || !("wakeLock" in navigator)) return;

        let lock: WakeLockSentinel | null = null;
        let stopped = false;

        const request = async () => {
            if (document.visibilityState !== "visible" || (lock !== null && !lock.released)) return;
            try {
                lock = await navigator.wakeLock.request("screen");
                if (stopped) void lock.release();
            } catch {
                // Refused, as on low battery. The screen dims as usual.
            }
        };

        void request();
        document.addEventListener("visibilitychange", request);
        return () => {
            stopped = true;
            document.removeEventListener("visibilitychange", request);
            void lock?.release();
        };
    }, []);
}
