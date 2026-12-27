import {clsx} from "clsx";
import type {RadioStation} from "../lib/types.ts";

// The icons a frequency's key shows: where it is heard. In the key's text colour.

function HeadphonesIcon({className}: {className?: string}) {
    return (
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" strokeLinecap="round" className={className}>
            <title>Headphones</title>
            <path d="M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3" />
        </svg>
    );
}

/** Where a frequency is heard, while RX is on: the headphones. */
function FrequencyIcons(props: {station: RadioStation; className?: string}) {
    const icon = clsx("shrink-0", props.className ?? "w-6 h-6");

    return <>{props.station.receive && <HeadphonesIcon className={icon} />}</>;
}

export default FrequencyIcons;
