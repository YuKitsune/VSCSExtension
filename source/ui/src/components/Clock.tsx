import {clsx} from "clsx";
import {useEffect, useState} from "react";
import {useVscsStore} from "../lib/store.ts";

type ClockMode = "Realtime" | "Relaxed" | "Day";

// The UTC clock from the vacs client (components/Clock.tsx). Click it to change what the second row shows.
function Clock() {
    const [mode, setMode] = useState<ClockMode>("Realtime");
    const [now, setNow] = useState(() => new Date());
    const linked = useVscsStore(state => state.linked);
    const connected = useVscsStore(state => state.session.connected);

    useEffect(() => {
        const interval = window.setInterval(() => setNow(new Date()), 1000);
        return () => window.clearInterval(interval);
    }, []);

    const seconds = now.getUTCSeconds();
    const second =
        mode === "Day"
            ? now.getUTCDate()
            : mode === "Relaxed"
              ? seconds - (seconds % 10)
              : seconds;

    const nextMode: Record<ClockMode, ClockMode> = {Realtime: "Relaxed", Relaxed: "Day", Day: "Realtime"};

    return (
        <div
            data-no-drag
            className="h-full px-1 border-r bg-[#c3c8ce] w-min whitespace-nowrap cursor-pointer"
            onClick={() => setMode(nextMode[mode])}
            title="Click to change what the clock shows"
        >
            <div className="h-1/2 flex items-center">
                <p className="font-bold leading-3 tracking-wider text-xl">
                    {pad(now.getUTCHours())}:{pad(now.getUTCMinutes())}
                </p>
            </div>
            <div className="h-1/2 flex items-center justify-between">
                <div className="h-full py-1.5 pl-0.5">
                    <div
                        className={clsx(
                            "shrink-0 h-3 w-3 rounded-full border",
                            !linked
                                ? "bg-red-400 border-red-700"
                                : connected
                                  ? "bg-green-600 border-green-700"
                                  : "bg-gray-400 border-gray-600",
                        )}
                        title={!linked ? "Not connected to vatSys" : connected ? "Connected to VATSIM" : "Not connected to VATSIM"}
                    />
                </div>
                <p className="font-bold leading-3 tracking-wider text-xl text-gray-500">{pad(second)}</p>
            </div>
        </div>
    );
}

const pad = (n: number) => n.toString().padStart(2, "0");

export default Clock;
