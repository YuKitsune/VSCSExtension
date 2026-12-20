import {clsx} from "clsx";
import {type PointerEvent, useEffect, useRef, useState} from "react";
import {setError, useVscsStore} from "../lib/store.ts";
import {transport} from "../lib/transport.ts";
import Button from "./Button.tsx";

const setPushToTalk = (value: boolean) => transport.invoke("radio_ptt", {value}).catch(setError);

// Push to talk: hold it down to transmit on the frequencies with TX on, as with the PTT key. Cornflower while
// transmitting, as the vacs client shows transmitting.
//
// It holds the pointer while pressed, so sliding off it does not lose the release, and it lets go if the page is hidden
// or loses focus. If this device drops off the network while holding it, the extension lets go.
function PttButton() {
    const transmitting = useVscsStore(state => state.transmitting);
    const linked = useVscsStore(state => state.linked);
    // Observers may listen, but not transmit
    const observer = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const enabled = linked && !observer;
    const [held, setHeld] = useState(false);
    const heldRef = useRef(false);

    const press = (event: PointerEvent<HTMLButtonElement>) => {
        if (event.button !== 0 || heldRef.current) return;
        event.preventDefault();
        event.currentTarget.setPointerCapture(event.pointerId);
        heldRef.current = true;
        setHeld(true);
        void setPushToTalk(true);
    };

    const release = () => {
        if (!heldRef.current) return;
        heldRef.current = false;
        setHeld(false);
        void setPushToTalk(false);
    };

    useEffect(() => {
        const onHidden = () => {
            if (document.visibilityState === "hidden") release();
        };
        window.addEventListener("blur", release);
        document.addEventListener("visibilitychange", onHidden);
        return () => {
            window.removeEventListener("blur", release);
            document.removeEventListener("visibilitychange", onHidden);
            release();
        };
    }, []);

    return (
        <Button
            color={transmitting ? "cornflower" : held ? "blue" : "cyan"}
            className={clsx("w-28 text-xl touch-none select-none", !enabled && "text-gray-500")}
            style={{WebkitTouchCallout: "none"}}
            disabled={!enabled}
            title={observer ? "Observers cannot transmit" : "Hold to transmit"}
            onPointerDown={press}
            onPointerUp={release}
            onPointerCancel={release}
            onLostPointerCapture={release}
            onContextMenu={e => e.preventDefault()}
        >
            PTT
        </Button>
    );
}

export default PttButton;
