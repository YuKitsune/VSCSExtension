import {type MouseEvent, type PointerEvent, useEffect, useRef, useState} from "react";
import {create} from "zustand";
import {setError, setTransmit, useVscsStore} from "./store.ts";
import {transport} from "./transport.ts";
import type {RadioStation} from "./types.ts";

/** How long a Tx key is held before it transmits on its frequency alone. */
export const HOLD_MS = 1000;

// Transmitting on the frequency alone, as the PTT button does on the frequencies with TX on
const beginTransmitting = (stationId: string) => transport.invoke("radio_transmit_begin", {id: stationId});
const endTransmitting = () => transport.invoke("radio_transmit_end");

// The frequency a Tx key on this page is held on, transmitting on it alone
const useHeldTx = create<{stationId: string | undefined}>(() => ({stationId: undefined}));

/**
 * Whether the controller is transmitting on this frequency: the one a held Tx key transmits on alone, else every
 * frequency with TX on.
 */
export function useIsTransmittingOn(station: RadioStation): boolean {
    const isTransmitting = useVscsStore(state => state.transmitting);
    const heldId = useHeldTx(state => state.stationId);
    if (!isTransmitting) return false;
    if (heldId !== undefined) return heldId === station.id;
    return station.transmit;
}

/**
 * A frequency's Tx key. A click turns its TX on or off, or does onClick when given. Held for HOLD_MS, it transmits on that frequency alone
 * (radio_transmit_begin with its id) until let go (radio_transmit_end). A press shorter than that is a click, and
 * nothing goes out.
 *
 * As push to talk, it holds the pointer while pressed, so sliding off the key does not lose the release, and lets go if
 * the page is hidden or loses focus, or the key can no longer transmit. If this device drops off the network while
 * holding it, the extension ends the transmission.
 */
export function useTxKey(station: RadioStation, isEnabled: boolean, onClick?: () => void) {
    // Held down past HOLD_MS: transmitting on its frequency alone
    const [isHeld, setIsHeld] = useState(false);
    const transmittingId = useRef<string | undefined>(undefined);
    const timer = useRef<number | undefined>(undefined);
    const current = useRef(station);
    current.current = station;
    const clickAction = useRef(onClick);
    clickAction.current = onClick;

    const click = () => {
        if (clickAction.current !== undefined) {
            clickAction.current();
            return;
        }
        void setTransmit(current.current, !current.current.transmit);
    };

    const cancelTimer = () => {
        if (timer.current === undefined) return false;
        window.clearTimeout(timer.current);
        timer.current = undefined;
        return true;
    };

    const letGo = () => {
        cancelTimer();
        const id = transmittingId.current;
        if (id === undefined) return;
        transmittingId.current = undefined;
        setIsHeld(false);
        useHeldTx.setState({stationId: undefined});
        void endTransmitting().catch(setError);
    };

    const onPointerDown = (event: PointerEvent<HTMLButtonElement>) => {
        if (event.button !== 0 || !isEnabled || timer.current !== undefined || transmittingId.current !== undefined) {
            return;
        }
        event.preventDefault();
        event.currentTarget.setPointerCapture(event.pointerId);
        timer.current = window.setTimeout(() => {
            timer.current = undefined;
            const id = current.current.id;
            transmittingId.current = id;
            setIsHeld(true);
            useHeldTx.setState({stationId: id});
            beginTransmitting(id).catch((e: unknown) => {
                // Refused (already transmitting, an observer): nothing to end
                if (transmittingId.current === id) {
                    transmittingId.current = undefined;
                    setIsHeld(false);
                    useHeldTx.setState({stationId: undefined});
                }
                setError(e);
            });
        }, HOLD_MS);
    };

    // Let go before HOLD_MS: a click
    const onPointerUp = () => {
        if (cancelTimer()) {
            click();
            return;
        }
        letGo();
    };

    // The click a pointer makes is onPointerUp's, unless it cannot transmit (then nothing is timed). Enter and Space
    // click it too, with no pointer (detail 0).
    const onClickEvent = (event: MouseEvent<HTMLButtonElement>) => {
        if (event.detail === 0 || !isEnabled) click();
    };

    useEffect(() => {
        if (!isEnabled) letGo();
    }, [isEnabled]);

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
        isHeld,
        handlers: {
            onPointerDown,
            onPointerUp,
            onPointerCancel: letGo,
            onLostPointerCapture: letGo,
            onClick: onClickEvent,
        },
    };
}
