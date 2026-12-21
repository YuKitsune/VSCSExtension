import {clsx} from "clsx";
import mission from "../assets/mission.svg";
import wrenchAndDriver from "../assets/wrench-and-driver.svg";
import {callsigns, frequencies, positions} from "../lib/recorded-calls.ts";
import type {RecordedCall} from "../lib/types.ts";
import {closeMenu, openMenu, pausePlayback, playLatest, resumePlayback, setAfk, useVscsStore} from "../lib/store.ts";
import Button from "./Button.tsx";

// The top row of keys from the vacs client (components/FunctionKeys.tsx). The settings, AFK, PLAY BACK and SAY AGAIN
// keys work: the other functions do not exist for vatSys lines yet, so their keys are shown
// disabled, as VACS shows the ones it does not have.
function FunctionKeys() {
    const menu = useVscsStore(state => state.menu);

    return (
        <div className="h-20 w-full flex flex-row gap-2 justify-between p-2 [&>button]:shrink-0">
            <Button color="cyan" className="text-slate-400" disabled>
                PRIO
            </Button>
            <Button color="cyan" className="text-slate-400" disabled>
                HOLD
            </Button>
            <Button color="cyan" className="text-slate-400" disabled>
                CONF
            </Button>
            <Button color="cyan" className="text-slate-400" disabled>
                <p>
                    SUITE
                    <br />
                    PICKUP
                </p>
            </Button>
            <Button color="cyan" className="text-slate-400" disabled>
                TRANS
            </Button>
            <AfkKey />
            <PlayBackKey />
            <SayAgainKey />
            <Button color="cyan" className="text-slate-400" disabled>
                SPLIT
            </Button>
            <Button
                color={menu === "settings" ? "blue" : "cyan"}
                className="h-full flex justify-center items-center"
                title="Settings"
                onClick={() => (menu === "settings" ? closeMenu() : openMenu("settings"))}
            >
                <img src={wrenchAndDriver} alt="Settings" className="h-12 w-12" draggable={false} />
            </Button>
            <Button color="cyan" className="h-full flex justify-center items-center" disabled>
                <img src={mission} alt="Mission" className="h-14 w-14 opacity-50" draggable={false} />
            </Button>
        </div>
    );
}

// AFK (away from keyboard): blue while on. Turning it on and off marks the PLAY BACK list ("Away from Keyboard 0402Z").
function AfkKey() {
    const afk = useVscsStore(state => state.afk.on);

    return (
        <Button
            color={afk ? "blue" : "cyan"}
            title={afk ? "Away from keyboard: press when you are back" : "Press when you are away from the keyboard"}
            onClick={() => void setAfk(!afk)}
        >
            AFK
        </Button>
    );
}

// Opens the list of recorded calls, as a menu over the main area. Blue while open.
function PlayBackKey() {
    const menu = useVscsStore(state => state.menu);
    const usable = useVscsStore(state => state.playback !== undefined);

    return (
        <Button
            color={menu === "playback" ? "blue" : "cyan"}
            className={clsx("h-full", !usable && "text-slate-400")}
            disabled={!usable}
            onClick={() => (menu === "playback" ? closeMenu() : openMenu("playback"))}
        >
            <p>
                PLAY
                <br />
                BACK
            </p>
        </Button>
    );
}

// Plays the newest call from someone else on a frequency; pressed again, pauses, then resumes. While replaying it shows
// who and where in the receiving colour, and BLOCKED in red when a station blocked the controller. The UI has no
// right click, so PLAY BACK's Stop key stops a replay.
function SayAgainKey() {
    const state = useVscsStore(state => state.playback);
    const blocked = useVscsStore(state => state.blocked.call);
    const usable = state?.available === true;
    const playback = state?.playing ?? null;

    let color: "cyan" | "cornflower" | "red" = "cyan";
    let label = (
        <p>
            SAY
            <br />
            AGAIN
        </p>
    );
    let title = usable ? "Replay the last call" : (state?.disabledReason ?? "Calls are not recorded");

    if (blocked !== null) {
        color = "red";
        label = <p>BLOCKED</p>;
        title = `Blocked by ${blocked.callsign} on ${blocked.where}: press to replay`;
    } else if (playback !== null) {
        color = "cornflower";
        label = (
            <p className="text-sm leading-4 break-all">
                {caller(playback.call)}
                <br />
                {channel(playback.call)}
            </p>
        );
        title = playback.paused ? "Paused: press to resume" : "Replaying: press to pause";
    }

    return (
        <Button
            color={color}
            className={clsx("overflow-hidden", !usable && "text-slate-400")}
            disabled={!usable}
            title={title}
            onClick={() =>
                void (playback === null ? playLatest() : playback.paused ? resumePlayback() : pausePlayback())
            }
        >
            {label}
        </Button>
    );
}

/** Who called: "You", the pilot, or the controllers on a line call. */
function caller(call: RecordedCall) {
    if (call.direction === "tx") return "You";
    if (call.direction === "coord") return positions(call).join(", ") || "?";
    return callsigns(call)[0] ?? "?";
}

/** The frequencies in MHz ("118.500 + 124.200"), or the line: "Hotline", "Coldline" or "Coord". */
const channel = (call: RecordedCall) => (call.direction === "coord" ? (call.line ?? "Coord") : frequencies(call));

export default FunctionKeys;
