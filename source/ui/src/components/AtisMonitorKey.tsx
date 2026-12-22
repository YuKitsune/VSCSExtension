import {pressAtisMonitor} from "../lib/store.ts";
import type {AtisMonitor} from "../lib/types.ts";
import Button from "./Button.tsx";
import ButtonLabel from "./ButtonLabel.tsx";

/**
 * An ATIS monitor button: listens to its ATIS. Not a direct access key: listening to an ATIS is neither a call nor a
 * transmission. Grey with the aerodrome, and green while its ATIS is received; pressing the one received stops it.
 */
function AtisMonitorKey({monitor}: {monitor: AtisMonitor}) {
    return (
        <Button
            color={monitor.receive ? "green" : "gray"}
            className="h-full w-full rounded leading-[1.125rem] p-1.5"
            title={monitor.callsign}
            onClick={() => void pressAtisMonitor(monitor)}
        >
            <ButtonLabel label={[monitor.aerodrome]} />
        </Button>
    );
}

export default AtisMonitorKey;
