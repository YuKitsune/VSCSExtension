import {clsx} from "clsx";
import {useVscsStore} from "../lib/store.ts";
import type {RadioStation} from "../lib/types.ts";

// The icons a frequency's key shows: where it is heard (the loudspeaker while SPEAKER ALL is on, else the headphones),
// and whether it is cross-coupled. In the key's text colour.

function SpeakerIcon({className}: {className?: string}) {
    return (
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" strokeLinecap="round" className={className}>
            <title>Loudspeaker</title>
            <path d="M4 9h4l5-4v14l-5-4H4z" fill="currentColor" />
            <path d="M16.5 8.5a5 5 0 0 1 0 7" />
            <path d="M19 6a8.5 8.5 0 0 1 0 12" />
        </svg>
    );
}

function HeadphonesIcon({className}: {className?: string}) {
    return (
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" strokeLinecap="round" className={className}>
            <title>Headphones</title>
            <path d="M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3" />
        </svg>
    );
}

function CrossCoupledIcon({className}: {className?: string}) {
    return (
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" className={className}>
            <title>Cross-coupled</title>
            <circle cx="8.5" cy="12" r="6" />
            <circle cx="15.5" cy="12" r="6" />
        </svg>
    );
}

/**
 * Where a frequency is heard, while RX is on: the loudspeaker while SPEAKER ALL is on, else the headphones. Then the
 * cross-coupling icon while it is cross-coupled.
 */
function FrequencyIcons(props: {station: RadioStation; className?: string}) {
    const isOnSpeaker = useVscsStore(state => state.audioOptions.isAllAudioOnSpeaker);
    const icon = clsx("shrink-0", props.className ?? "w-6 h-6");

    return (
        <>
            {props.station.receive &&
                (isOnSpeaker ? <SpeakerIcon className={icon} /> : <HeadphonesIcon className={icon} />)}
            {props.station.isCrossCoupled && <CrossCoupledIcon className={icon} />}
        </>
    );
}

export default FrequencyIcons;
