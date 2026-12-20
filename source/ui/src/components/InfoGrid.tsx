import {useVscsStore} from "../lib/store.ts";

// The info grid from the vacs client (components/InfoGrid.tsx): who is connected, and the last error.
function InfoGrid() {
    const linked = useVscsStore(state => state.linked);
    const session = useVscsStore(state => state.session);
    const error = useVscsStore(state => state.error);
    const primary = useVscsStore(state => state.stations.find(s => s.transmit));

    const connection = !linked ? "NO VATSYS" : session.connected ? "VATSIM" : "OFFLINE";
    const position = session.callsign ?? "";
    const frequency = primary !== undefined ? (primary.frequency / 1_000_000).toFixed(3) : "";

    return (
        <div className="grid grid-rows-2 w-full h-full" style={{gridTemplateColumns: "25% 32.5% 42.5%"}}>
            <div className="info-grid-cell" title={connection}>
                {connection}
            </div>
            <div className="info-grid-cell">vatSys VSCS</div>
            <div className="info-grid-cell"></div>
            <div className="info-grid-cell" title={position}>
                {position}
                {frequency !== "" && ` (${frequency})`}
            </div>
            <div className="info-grid-cell"></div>
            <div className="info-grid-cell uppercase" title={error}>
                {error}
            </div>
        </div>
    );
}

export default InfoGrid;
