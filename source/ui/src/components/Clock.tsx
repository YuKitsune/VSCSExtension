import {useEffect, useState} from "react";

// The UTC clock, as hh:mm:ssZ, at the left of the top bar.
function Clock() {
    const [now, setNow] = useState(() => new Date());

    useEffect(() => {
        const interval = window.setInterval(() => setNow(new Date()), 1000);
        return () => window.clearInterval(interval);
    }, []);

    return (
        <div className="h-full px-2 flex items-center border-r border-gray-700 bg-[#c3c8ce] whitespace-nowrap">
            <p className="font-bold tracking-wider text-xl tabular-nums">
                {pad(now.getUTCHours())}:{pad(now.getUTCMinutes())}:{pad(now.getUTCSeconds())}Z
            </p>
        </div>
    );
}

const pad = (n: number) => n.toString().padStart(2, "0");

export default Clock;
