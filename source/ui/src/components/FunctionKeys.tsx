import {clsx} from "clsx";
import mission from "../assets/mission.svg";
import wrenchAndDriver from "../assets/wrench-and-driver.svg";
import {closeMenu, openMenu, pressSayAgain, setAfk, useVscsStore} from "../lib/store.ts";
import Button from "./Button.tsx";

// The top row of keys from the vacs client (components/FunctionKeys.tsx). The settings key, and Say Again's DIV, PLAY
// BACK and SAY AGAIN keys work: the other functions do not exist for vatSys lines yet, so their keys are shown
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
            <DivKey />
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
function DivKey() {
    const sayAgain = useVscsStore(state => state.sayAgain);
    const usable = sayAgain?.available === true;
    const afk = sayAgain?.afk === true;

    return (
        <Button
            color={afk ? "blue" : "cyan"}
            className={clsx(!usable && "text-slate-400")}
            disabled={!usable}
            title={afk ? "Away from keyboard: press when you are back" : "Press when you are away from the keyboard"}
            onClick={() => void setAfk(!afk)}
        >
            {afk ? (
                <p>
                    DIV
                    <br />
                    AFK
                </p>
            ) : (
                "DIV"
            )}
        </Button>
    );
}

// Opens Say Again's list of recorded calls, as a menu over the main area. Blue while open.
function PlayBackKey() {
    const menu = useVscsStore(state => state.menu);
    const usable = useVscsStore(state => state.sayAgain !== undefined);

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
// who and where in the receiving colour, and BLOCKED in red when a station called over the controller. The UI has no
// right click, so PLAY BACK's Stop key stops a replay.
function SayAgainKey() {
    const sayAgain = useVscsStore(state => state.sayAgain);
    const usable = sayAgain?.available === true;
    const blocked = sayAgain?.blocked ?? null;
    const playback = sayAgain?.playback ?? null;

    let color: "cyan" | "cornflower" | "red" = "cyan";
    let label = (
        <p>
            SAY
            <br />
            AGAIN
        </p>
    );
    let title = usable ? "Replay the last call" : (sayAgain?.disabledReason ?? "Say Again is not available");

    if (blocked !== null) {
        color = "red";
        label = <p>BLOCKED</p>;
        title = `Blocked by ${blocked.callsign} on ${blocked.where}: press to replay`;
    } else if (playback !== null) {
        color = "cornflower";
        label = (
            <p className="text-sm leading-4 break-all">
                {playback.who}
                <br />
                {playback.where}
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
            onClick={() => void pressSayAgain()}
        >
            {label}
        </Button>
    );
}

export default FunctionKeys;
