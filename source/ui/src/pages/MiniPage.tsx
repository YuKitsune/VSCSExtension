import {clsx} from "clsx";
import {useRef} from "react";
import maximize from "../assets/maximize-2.svg";
import Button from "../components/Button.tsx";
import {useBlockedFlash} from "../lib/blink.ts";
import {ownStations} from "../lib/radio.ts";
import {setMini, setReceive, useVscsStore} from "../lib/store.ts";
import {txKeyTitle, useTxKey} from "../lib/txKey.ts";
import {type CoordinationLine, type LineKey, type RadioStation, sameLine} from "../lib/types.ts";
import {LineKey as LineButton} from "./PhonePage.tsx";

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

    return (
        <div className="h-full flex flex-row gap-1.5 p-1.5">
            <div className="w-[5.5rem] h-[5.5rem] shrink-0">
                {line !== undefined ? <LineButton line={line} /> : <MiniFrequency />}
            </div>
            <Button
                color="cyan"
                className="w-16 h-[5.5rem] shrink-0 flex justify-center items-center"
                disabled={!linked}
                title="Back to the whole VSCS"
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
// frequency, with its Rx and Tx keys under them, as on its frequency object. Guard and Unicom, which are always listed,
// only when heard.
function MiniFrequency() {
    const station = useVscsStore(
        state =>
            state.stations.find(s => s.id === state.lastReceived) ??
            state.stations.find(s => s.receive) ??
            ownStations(state.stations)[0],
    );
    const transmitting = useVscsStore(state => state.transmitting);
    const observer = useVscsStore(state => state.session.connected && !state.session.canTransmit);
    const blocked = useVscsStore(state => station !== undefined && state.blocked.frequencies.includes(station.frequency));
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

    const rxActive = station.receiving;
    const txActive = transmitting && station.transmit;

    return (
        <div className="w-full h-full grid grid-rows-[1fr_2.25rem] grid-cols-2 bg-gray-300 rounded-md border border-gray-800 override-gray overflow-hidden">
            <div
                className={clsx(
                    "col-span-2 flex flex-col justify-center items-center font-semibold border-b border-gray-800",
                    flash && blocked && "bg-red-500",
                )}
                title={stationTitle(station)}
            >
                <p className="text-sm leading-4 max-w-full truncate px-1">{station.name}</p>
                <p className="text-sm leading-4">{(station.frequency / 1_000_000).toFixed(3)}</p>
            </div>
            <Button
                color={station.receive ? (rxActive || txActive ? "cornflower" : "emerald") : "gray"}
                className="h-full w-full !outline-0 !rounded-none !rounded-bl-md flex justify-center items-center text-sm"
                onClick={() => void setReceive(station, !station.receive)}
            >
                Rx
            </Button>
            <MiniTxKey station={station} txActive={txActive} observer={observer} />
        </div>
    );
}

// As the frequency object's: a click turns TX on or off, and holding it transmits on the frequency alone
function MiniTxKey({station, txActive, observer}: {station: RadioStation; txActive: boolean; observer: boolean}) {
    const enabled = !observer;
    const tx = useTxKey(station, enabled);

    return (
        <Button
            color={tx.held && !txActive ? "blue" : station.transmit ? (txActive ? "cornflower" : "emerald") : "gray"}
            className={clsx(
                "h-full w-full !outline-0 !rounded-none !rounded-br-md flex justify-center items-center text-sm touch-none select-none",
                !enabled && "text-gray-500",
            )}
            disabled={!enabled}
            title={txKeyTitle(station, observer)}
            {...tx.handlers}
        >
            Tx
        </Button>
    );
}

const stationTitle = (station: RadioStation) =>
    station.receivingCallsigns.length > 0 ? `${station.name}: ${station.receivingCallsigns.join(", ")}` : station.name;

export default MiniPage;
