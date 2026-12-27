import {clsx} from "clsx";
import {useRef} from "react";
import maximize from "../assets/maximize-2.svg";
import Button from "../components/Button.tsx";
import {useBlockedFlash} from "../lib/blink.ts";
import {shownBlocked} from "../lib/features/alerts.ts";
import {setMini, useVscsStore} from "../lib/store.ts";
import {useTxKey} from "../lib/tx-key.ts";
import {type CoordinationLine, type LineKey, type RadioStation, sameLine} from "../lib/types.ts";
import Key from "../components/Key.tsx";
import RadioKey from "../components/RadioKey.tsx";
import {bindLine, useBindingContext} from "../lib/keys.ts";

/**
 * Mini mode: the vatSys window shrunk to one key, the size of a direct access key, and a key to maximise it again. While a call is on a line
 * (ringing in or out, or connected, hotlines too) the key is that line's, until the call ends. Otherwise it is the
 * frequency the last transmission was received on.
 *
 * The window's size is the extension's (VscsBrowserWindow's MiniClientSize): keep the two in step.
 */
function MiniPage() {
    const lines = useVscsStore(state => state.lines);
    const linked = useVscsStore(state => state.linked);
    const line = useCallLine(lines);
    const context = useBindingContext();

    return (
        <div className="h-full flex flex-row gap-1.5 p-1.5">
            <div className="w-[5.5rem] h-[5.5rem] shrink-0">
                {line !== undefined ? <Key binding={bindLine(line, context)} /> : <MiniFrequency />}
            </div>
            <Button
                color="cyan"
                className="w-16 h-[5.5rem] shrink-0 flex justify-center items-center"
                disabled={!linked}
                onClick={() => void setMini(false)}
            >
                <img
                    src={maximize}
                    alt="Maximise"
                    className={clsx("h-8 w-8", !linked && "opacity-50")}
                    draggable={false}
                />
            </Button>
        </div>
    );
}

// The line with a call on it: the one already shown while its call lasts, else one ringing in, else any other call
function useCallLine(lines: CoordinationLine[]): CoordinationLine | undefined {
    const shown = useRef<LineKey | undefined>(undefined);
    const current = shown.current;
    const line =
        (current !== undefined ? lines.find(l => sameLine(l.key, current) && l.state !== "idle") : undefined) ??
        lines.find(l => l.state === "incoming") ??
        lines.find(l => l.state !== "idle");
    shown.current = line?.key;
    return line;
}

// The frequency the last transmission was received on, else the first one with RX on, else the first one: its name and
// frequency's key
function MiniFrequency() {
    const station = useVscsStore(
        state =>
            state.stations.find(s => s.id === state.lastReceived) ??
            state.stations.find(s => s.receive) ??
            state.stations[0],
    );
    const observer = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const blocked = useVscsStore(state => station !== undefined && shownBlocked(state).frequencies.includes(station.frequency));
    const flash = useBlockedFlash();

    if (station === undefined) {
        return (
            <div className="w-full h-full p-1 rounded-md bg-gray-300 border border-gray-800 flex justify-center items-center text-center text-sm leading-4 text-slate-600">
                <p>
                    No
                    <br />
                    freqs
                </p>
            </div>
        );
    }

    return <MiniRadioKey station={station} isBlockedFlash={flash && blocked} isObserver={observer} />;
}

// The frequency's key, as on the radio panel. As its Tx key: a click turns TX on or off, and holding it transmits on
// the frequency alone
function MiniRadioKey(props: {station: RadioStation; isBlockedFlash: boolean; isObserver: boolean}) {
    const {station, isBlockedFlash, isObserver} = props;
    const tx = useTxKey(station, !isObserver);

    return (
        <RadioKey
            station={station}
            isSelected={tx.isHeld}
            isBlockedFlash={isBlockedFlash}
            className="touch-none select-none"
            disabled={isObserver}
            {...tx.handlers}
        />
    );
}

export default MiniPage;
