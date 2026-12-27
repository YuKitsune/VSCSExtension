import {useEffect} from "react";
import {useVscsStore} from "./store.ts";

/** The border widths, in px at zoom 1, that keys draw their bevels with (border-2, border-3, border-4). */
const WIDTHS = [2, 3, 4];

/**
 * Keeps the keys' bevels in proportion at any zoom. Chromium rounds a border's width down to whole screen pixels, so at
 * 95% a 2px bevel (1.9 screen pixels) is drawn 1 pixel wide, half its size. This sets --border-2, -3 and -4 (Tailwind's
 * border-2, border-3 and border-4) to the width that comes to the nearest whole number of screen pixels instead.
 *
 * The scale from CSS pixels to screen pixels is measured, so it takes in every zoom: the extension's (the browser's
 * zoom, in devicePixelRatio), the UI's own in a browser (CSS zoom, in the measured size), and the display's.
 */
export function useSnappedBorders() {
    const zoom = useVscsStore(state => state.zoom);

    useEffect(() => {
        const apply = () => {
            const probe = document.createElement("div");
            probe.style.cssText = "position:absolute;visibility:hidden;width:100px;height:0";
            document.body.appendChild(probe);
            const scale = (probe.getBoundingClientRect().width / 100) * window.devicePixelRatio;
            probe.remove();
            if (!(scale > 0)) return;

            for (const width of WIDTHS) {
                // A hair over the whole number, so rounding it down keeps it
                const pixels = Math.max(1, Math.round(width * scale)) + 0.01;
                document.documentElement.style.setProperty(`--border-${width}`, `${pixels / scale}px`);
            }
        };

        apply();
        // The browser's zoom and the display change devicePixelRatio, and resize the window
        const resolution = window.matchMedia(`(resolution: ${window.devicePixelRatio}dppx)`);
        resolution.addEventListener("change", apply);
        window.addEventListener("resize", apply);
        return () => {
            resolution.removeEventListener("change", apply);
            window.removeEventListener("resize", apply);
        };
    }, [zoom]);
}
