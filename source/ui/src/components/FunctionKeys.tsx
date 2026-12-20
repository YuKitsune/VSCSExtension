import mission from "../assets/mission.svg";
import wrenchAndDriver from "../assets/wrench-and-driver.svg";
import {closeMenu, openMenu, useVscsStore} from "../lib/store.ts";
import Button from "./Button.tsx";

// The top row of keys from the vacs client (components/FunctionKeys.tsx). Only the settings key works: the other
// functions do not exist for vatSys lines yet, so their keys are shown disabled, as VACS shows the ones it does not have.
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
            <Button color="cyan" className="text-slate-400" disabled>
                DIV
            </Button>
            <Button color="cyan" className="text-slate-400 h-full" disabled>
                <p>
                    PLAY
                    <br />
                    BACK
                </p>
            </Button>
            <Button color="cyan" className="text-slate-400" disabled>
                <p>
                    SAY
                    <br />
                    AGAIN
                </p>
            </Button>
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

export default FunctionKeys;
