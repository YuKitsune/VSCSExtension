import {clsx} from "clsx";
import type {RadioStation} from "../lib/types.ts";

// The icons a frequency's key shows: whether it is cross-coupled. In the key's text colour.

function CrossCoupledIcon({className}: {className?: string}) {
    return (
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" className={className}>
            <title>Cross-coupled</title>
            <circle cx="8.5" cy="12" r="6" />
            <circle cx="15.5" cy="12" r="6" />
        </svg>
    );
}

/** The cross-coupling icon while the frequency is cross-coupled. */
function FrequencyIcons(props: {station: RadioStation; className?: string}) {
    if (!props.station.isCrossCoupled) return null;
    return <CrossCoupledIcon className={clsx("shrink-0", props.className ?? "w-6 h-6")} />;
}

export default FrequencyIcons;
