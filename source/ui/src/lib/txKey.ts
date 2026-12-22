import {type MouseEvent, type PointerEvent, useEffect, useRef, useState} from "react";
import {setError, setTransmit} from "./store.ts";
import {transport} from "./transport.ts";
import type {RadioStation} from "./types.ts";

/** How long a Tx key is held before it transmits on its frequency alone. */
export const HOLD_MS = 1000;

const holdTransmit = (stationId: string, value: boolean) => transport.invoke("radio_hold_tx", {id: stationId, value});

/**
 * A frequency's Tx key. A click turns its TX on or off. Held for HOLD_MS, it transmits on that frequency alone until let
 * go (radio_hold_tx): the extension turns TX on there and off everywhere else, keys the radio, and gives the TX back
 * after. A press shorter than that is a click, and nothing goes out.
 *
 * As push to talk, it holds the pointer while pressed, so sliding off the key does not lose the release, and lets go if
 * the page is hidden or loses focus, or the key can no longer transmit. If this device drops off the network while
 * holding it, the extension lets go.
 */
export function useTxKey(station: RadioStation, enabled: boolean) {
    // Sent radio_hold_tx: the key is held down past HOLD_MS
    const [held, setHeld] = useState(false);
    const heldId = useRef<string | undefined>(undefined);
    const timer = useRef<number | undefined>(undefined);
    const current = useRef(station);
    current.current = station;

    const cancelTimer = () => {
        if (timer.current === undefined) return false;
        window.clearTimeout(timer.current);
        timer.current = undefined;
        return true;
    };

    const letGo = () => {
        cancelTimer();
        const id = heldId.current;
        if (id === undefined) return;
        heldId.current = undefined;
        setHeld(false);
        void holdTransmit(id, false).catch(setError);
    };

    const onPointerDown = (event: PointerEvent<HTMLButtonElement>) => {
        if (event.button !== 0 || !enabled || timer.current !== undefined || heldId.current !== undefined) return;
        event.preventDefault();
        event.currentTarget.setPointerCapture(event.pointerId);
        timer.current = window.setTimeout(() => {
            timer.current = undefined;
            const id = current.current.id;
            heldId.current = id;
            setHeld(true);
            holdTransmit(id, true).catch((e: unknown) => {
                // Refused (another key held, push to talk down, an observer): nothing to let go of
                if (heldId.current === id) {
                    heldId.current = undefined;
                    setHeld(false);
                }
                setError(e);
            });
        }, HOLD_MS);
    };

    // Let go before HOLD_MS: a click
    const onPointerUp = () => {
        if (cancelTimer()) {
            void setTransmit(current.current, !current.current.transmit);
            return;
        }
        letGo();
    };

    // The click a pointer makes is onPointerUp's. Enter and Space click it too, with no pointer (detail 0).
    const onClick = (event: MouseEvent<HTMLButtonElement>) => {
        if (event.detail === 0) void setTransmit(current.current, !current.current.transmit);
    };

    useEffect(() => {
        if (!enabled) letGo();
    }, [enabled]);

    useEffect(() => {
        const onHidden = () => {
            if (document.visibilityState === "hidden") letGo();
        };
        window.addEventListener("blur", letGo);
        document.addEventListener("visibilitychange", onHidden);
        return () => {
            window.removeEventListener("blur", letGo);
            document.removeEventListener("visibilitychange", onHidden);
            letGo();
        };
    }, []);

    return {
        held,
        handlers: {
            onPointerDown,
            onPointerUp,
            onPointerCancel: letGo,
            onLostPointerCapture: letGo,
            onClick,
        },
    };
}

/** The Tx key's tooltip. */
export function txKeyTitle(station: RadioStation, observer: boolean): string {
    if (observer) return "Observers cannot transmit";
    return `Click: Tx on or off. Hold ${HOLD_MS / 1000} s: transmit on ${station.name} alone until you let go.`;
}
