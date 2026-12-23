import {useEffect, useState} from "react";
import {shownBlocked} from "./features/alerts.ts";
import {useVscsStore} from "./store.ts";

const BLINK_INTERVAL_MS = 500;

/**
 * The blink phase shared by every key, so that all the ringing and busy keys blink together, as in VACS. It only runs
 * while a line rings or is busy.
 */
export function useBlink(): boolean {
    const ringing = useVscsStore(state =>
        state.lines.some(line => line.state === "incoming" || line.state === "outgoing" || line.busy),
    );
    return useBlinkWhile(ringing);
}

/**
 * The BLOCKED flash: on while a station is blocking the controller, for the frequency it is blocking
 * (the radio page's frequency objects).
 */
export function useBlockedFlash(): boolean {
    const blocked = useVscsStore(state => shownBlocked(state).frequencies.length > 0);
    return useBlinkWhile(blocked);
}

function useBlinkWhile(active: boolean): boolean {
    const [blink, setBlink] = useState(false);

    useEffect(() => {
        if (!active) {
            setBlink(false);
            return;
        }

        setBlink(true);
        const interval = window.setInterval(() => setBlink(b => !b), BLINK_INTERVAL_MS);
        return () => window.clearInterval(interval);
    }, [active]);

    return blink;
}
