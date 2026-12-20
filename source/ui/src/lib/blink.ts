import {useEffect, useState} from "react";
import {useVscsStore} from "./store.ts";

const BLINK_INTERVAL_MS = 500;

/**
 * The blink phase shared by every key, so that all the ringing keys blink together, as in VACS. It only runs while a
 * line rings.
 */
export function useBlink(): boolean {
    const ringing = useVscsStore(state =>
        state.lines.some(line => line.state === "incoming" || line.state === "outgoing"),
    );
    const [blink, setBlink] = useState(false);

    useEffect(() => {
        if (!ringing) {
            setBlink(false);
            return;
        }

        setBlink(true);
        const interval = window.setInterval(() => setBlink(b => !b), BLINK_INTERVAL_MS);
        return () => window.clearInterval(interval);
    }, [ringing]);

    return blink;
}
