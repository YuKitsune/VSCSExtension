import {clsx} from "clsx";
import {useVscsStore} from "../lib/store.ts";

// The info grid from the vacs client (components/InfoGrid.tsx), in one row: whether vatSys is connected to VATSIM,
// the controller's position, and the last error.
function InfoGrid() {
    const linked = useVscsStore(state => state.linked);
    const session = useVscsStore(state => state.session);
    const error = useVscsStore(state => state.error);
    // The controller's own: the network is never told Guard's or Unicom's frequency
    const primary = useVscsStore(state => state.stations.find(s => s.transmit && !s.special));

    // Without the extension the UI cannot know, so that is not connected either
    const connected = linked && session.connected;
    const connection = connected ? "CONNECTED" : "NOT CONNECTED";
    const position = session.callsign ?? "";
    const frequency = primary !== undefined ? (primary.frequency / 1_000_000).toFixed(3) : "";

    return (
        <div className="grid w-full h-full min-w-0" style={{gridTemplateColumns: "25% 32.5% 42.5%"}}>
            <div
                className={clsx("info-grid-cell", !connected && "text-red-700")}
                title={linked ? connection : "Not connected to vatSys"}
            >
                {connection}
            </div>
            <div className="info-grid-cell" title={position}>
                {position}
                {frequency !== "" && ` (${frequency})`}
            </div>
            <div className="info-grid-cell uppercase" title={error}>
                {error}
            </div>
        </div>
    );
}

export default InfoGrid;
