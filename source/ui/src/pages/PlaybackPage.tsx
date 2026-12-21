import {clsx} from "clsx";
import {type ReactNode, useMemo, useState} from "react";
import {createPortal} from "react-dom";
import Button from "../components/Button.tsx";
import CloseButton from "../components/CloseButton.tsx";
import List from "../components/telephone/List.tsx";
import {callsigns, frequencyText, positions} from "../lib/recordings.ts";
import {
    deleteAllRecordings,
    pausePlayback,
    playRecording,
    resumePlayback,
    stopPlayback,
    useVscsStore,
} from "../lib/store.ts";
import type {AfkPeriod, Recording} from "../lib/types.ts";

/** A row of the list: a recording, or an AFK marker ("Away from Keyboard 0402Z", "Back at Keyboard 0431Z"). */
type PlaybackRow =
    {kind: "recording"; recording: Recording; atUtc: null} | {kind: "away" | "back"; recording: null; atUtc: string};

// The PLAY BACK window, in a blue frame over the panels (App.tsx sizes it), as a VSCS's: the records kept on
// the frequencies and lines, newest first, in the call list's table (List), each with its type (Rx, Tx, or Ph for a
// line call), start time (UTC) and ID (the frequency, the telephone party, or CONF). A record is selected with a
// press, and played with the keys along the bottom (Play, Play continuous, Stop), or with a double press; the play
// keys wait for a record with audio to be selected. A bar above the keys shows how far the replay has got. DELETE ALL
// asks first.
function PlaybackPage() {
    const state = useVscsStore(state => state.playback);
    const recordings = useVscsStore(state => state.playbackRecordings);
    const afkPeriods = useVscsStore(state => state.afk.periods);
    const settings = useVscsStore(state => state.playbackSettings);
    const selectedPilot = useVscsStore(state => state.selectedPilot);
    const [chosen, setChosen] = useState<number>();
    const [confirmingDelete, setConfirmingDelete] = useState(false);

    const playback = state?.playing ?? null;
    const rows = useMemo(() => withAfkMarkers(recordings, afkPeriods), [recordings, afkPeriods]);
    // A chosen record that is no longer kept is forgotten
    const chosenId = rows.some(r => r.recording?.id === chosen) ? chosen : undefined;
    // The play keys act on the chosen record, and only on one with audio: not a line recording where nobody spoke
    const playable = rows.some(r => r.recording !== null && r.recording.id === chosenId && !r.recording.silent);
    const progress =
        playback !== null && playback.lengthSeconds > 0
            ? Math.min(1, Math.max(0, playback.positionSeconds / playback.lengthSeconds))
            : 0;
    // The chosen record is playing: the Play key pauses it
    const pausable = playback !== null && playback.recording.id === chosenId && !playback.paused;

    const pilot = settings?.highlightSelectedPilot ? selectedPilot : null;
    const playingAt = playback === null ? -1 : rows.findIndex(r => r.recording?.id === playback.recording.id);

    // The play keys pause or resume the record playing, and play any other from the start
    function playOrPause(id: number, continuous: boolean) {
        if (playback?.recording.id === id) return playback.paused ? resumePlayback() : pausePlayback();
        return playRecording(id, continuous);
    }

    return (
        <div className="h-full w-full bg-blue-700 p-1.5 flex flex-col rounded-sm">
            <div className="w-full grow min-h-0 bg-[#B5BBC6] flex flex-col">
                <div className="w-full grow min-h-0 p-2 pb-0">
                    {state?.available === false ? (
                        <Notice>Nothing is recorded: {state.disabledReason}</Notice>
                    ) : rows.length === 0 ? (
                        <Notice>
                            No records. Transmissions on your frequencies are kept here for{" "}
                            {settings?.retentionMinutes ?? 5} minutes, and line calls for{" "}
                            {settings?.coordRetentionMinutes ?? 10}.
                        </Notice>
                    ) : (
                        <List
                            className="w-full h-full"
                            items={rows}
                            selected={index => rows[index]?.recording != null && rows[index].recording?.id === chosenId}
                            onSelect={index => {
                                const recording = rows[index].recording;
                                if (recording !== null) setChosen(recording.id);
                            }}
                            onActivate={index => {
                                const recording = rows[index].recording;
                                if (recording !== null && !recording.silent) void playOrPause(recording.id, false);
                            }}
                            background={row =>
                                row.recording === null
                                    ? "bg-gray-200 text-gray-600"
                                    : row.recording.id === playback?.recording.id
                                      ? "bg-[#5B95F9]"
                                      : pilot != null && isFrom(row.recording, pilot.callsign)
                                        ? "bg-[#ffdf9e]"
                                        : row.recording.silent
                                          ? "bg-yellow-50 text-gray-500"
                                          : undefined
                            }
                            reveal={playingAt}
                            columns={["4rem", "6.5rem", "1fr"]}
                            row={row => cells(row)}
                        />
                    )}
                </div>
                <div className="w-full shrink-0 px-2 pt-2 flex flex-row items-center gap-2 font-semibold tabular-nums">
                    <span className="w-12 text-right">
                        {playback === null ? "" : duration(playback.positionSeconds)}
                    </span>
                    <div
                        className="grow h-4 bg-yellow-50 border border-gray-500"
                        title={playback === null ? "Nothing is playing" : id(playback.recording)}
                    >
                        <div
                            className="h-full bg-blue-700 transition-[width] duration-200 ease-linear"
                            style={{width: `${progress * 100}%`}}
                        />
                    </div>
                    <span className="w-12">{playback === null ? "" : duration(playback.lengthSeconds)}</span>
                </div>
                <div className="h-20 w-full shrink-0 flex flex-row gap-2 p-2 [&>button]:h-full">
                    <Button
                        color="gray"
                        className={clsx("w-[4.5rem]", !playable && "text-slate-400")}
                        disabled={!playable}
                        title={pausable ? "Pause" : "Play the selected record"}
                        onClick={() => chosenId !== undefined && void playOrPause(chosenId, false)}
                    >
                        {pausable ? <PauseIcon /> : <PlayIcon />}
                    </Button>
                    <Button
                        color={playback?.continuous ? "blue" : "gray"}
                        className={clsx("w-[4.5rem]", !playable && "text-slate-400")}
                        disabled={!playable}
                        title="Play the selected record, and on into the newer records"
                        onClick={() => chosenId !== undefined && void playOrPause(chosenId, true)}
                    >
                        <PlayContinuousIcon />
                    </Button>
                    <Button color="gray" className="w-[4.5rem]" title="Stop" onClick={() => void stopPlayback()}>
                        <StopIcon />
                    </Button>
                    <div className="grow" />
                    <Button
                        color="gray"
                        className="w-[4.5rem] text-sm leading-4"
                        disabled={rows.every(r => r.recording === null)}
                        onClick={() => setConfirmingDelete(true)}
                    >
                        <p>
                            DELETE
                            <br />
                            ALL
                        </p>
                    </Button>
                    <CloseButton />
                </div>
            </div>
            {confirmingDelete && (
                <DeleteAllDialog
                    onYes={() => {
                        setConfirmingDelete(false);
                        setChosen(undefined);
                        void deleteAllRecordings();
                    }}
                    onNo={() => setConfirmingDelete(false)}
                />
            )}
        </div>
    );
}

/**
 * The recordings (newest first) with a marker where each time away started and ended. The newest time away's markers are
 * always shown; older ones only between two recordings, so the list doesn't start or end with them.
 */
function withAfkMarkers(recordings: Recording[], periods: AfkPeriod[]): PlaybackRow[] {
    const latest = periods.length > 0 ? periods[periods.length - 1] : undefined;
    const time = (iso: string) => parseUtc(iso).getTime();
    // Newest first, as the recordings are; Back above Away at the same moment
    const markers = periods
        .flatMap(p => [
            {kind: "away" as const, atUtc: p.startUtc},
            ...(p.endUtc === null ? [] : [{kind: "back" as const, atUtc: p.endUtc}]),
        ])
        .sort((a, b) => time(b.atUtc) - time(a.atUtc) || (a.kind === b.kind ? 0 : a.kind === "back" ? -1 : 1));

    const rows: PlaybackRow[] = [];
    let next = 0;
    for (let i = 0; i <= recordings.length; i++) {
        // The markers newer than this recording go above it
        while (
            next < markers.length &&
            (i === recordings.length || time(markers[next].atUtc) > time(recordings[i].endUtc))
        ) {
            const marker = markers[next++];
            const ofLatest =
                latest !== undefined && marker.atUtc === (marker.kind === "away" ? latest.startUtc : latest.endUtc);
            if (ofLatest || (i > 0 && i < recordings.length)) rows.push({...marker, recording: null});
        }

        if (i < recordings.length) rows.push({kind: "recording", recording: recordings[i], atUtc: null});
    }

    return rows;
}

// A row's cells: a record's type, time and ID, or an AFK marker across the time and ID
function cells(row: PlaybackRow): ReactNode[] {
    if (row.recording === null) {
        return [
            <span />,
            <span className="tabular-nums">{clockTime(row.atUtc)}</span>,
            <span className="truncate">{row.kind === "away" ? "Away from Keyboard" : "Back at Keyboard"}</span>,
        ];
    }

    const recording = row.recording;
    return [
        <span>{type(recording)}</span>,
        <span className="tabular-nums">{clockTime(recording.startUtc)}</span>,
        <span className="truncate" title={recording.silent ? "Nobody spoke on this call" : undefined}>
            {id(recording)}
            {(recording.blockedWhileTransmitting || recording.blocked) && (
                <span className="ml-3 text-red-700">BLOCKED</span>
            )}
        </span>,
    ];
}

// Asks before deleting every record, as a VSCS does: a grey box with a red frame over the dimmed VSCS
function DeleteAllDialog({onYes, onNo}: {onYes: () => void; onNo: () => void}) {
    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div className="z-50 fixed inset-0 flex justify-center items-center bg-[rgba(0,0,0,0.5)]" onClick={onNo}>
            <div
                className="bg-gray-300 border-4 border-red-600 w-[22rem] max-w-[95vw] flex flex-col"
                onClick={e => e.stopPropagation()}
            >
                <p className="m-2 h-24 bg-zinc-100 flex items-center justify-center font-mono">Delete all records?</p>
                <div className="flex flex-row justify-between p-2 [&>button]:h-14 [&>button]:w-24">
                    <Button color="gray" onClick={onYes}>
                        Yes
                    </Button>
                    <Button color="gray" onClick={onNo}>
                        No
                    </Button>
                </div>
            </div>
        </div>,
        document.body,
    );
}

function Notice({children}: {children: ReactNode}) {
    return (
        <p className="h-full p-4 flex items-center justify-center text-center font-sans text-slate-700">{children}</p>
    );
}

/** Rx, Tx, or Ph for a line call. */
const type = (recording: Recording) =>
    recording.direction === "rx" ? "Rx" : recording.direction === "tx" ? "Tx" : "Ph";

/** The frequencies, with who was on them; the telephone party; or CONF for a line call with more than one. */
function id(recording: Recording) {
    if (recording.direction === "coord") {
        const parties = positions(recording);
        if (parties.length > 1) return "CONF";
        return parties[0] ?? recording.line ?? "?";
    }

    return frequencyText(recording);
}

/** A transmission from this pilot. */
const isFrom = (recording: Recording, callsign: string) =>
    recording.direction === "rx" && callsigns(recording).some(c => c.toUpperCase() === callsign.toUpperCase());

/** The extension sends UTC times; one without a zone is read as UTC too, not local time. */
function parseUtc(iso: string): Date {
    return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(iso) ? iso : `${iso}Z`);
}

const pad = (n: number) => n.toString().padStart(2, "0");

/** A length or a position in a recording: "0:07". */
const duration = (seconds: number) => {
    const whole = Math.max(0, Math.floor(seconds));
    return `${Math.floor(whole / 60)}:${pad(whole % 60)}`;
};

/** "12:34:56", UTC. */
function clockTime(iso: string) {
    const d = parseUtc(iso);
    return `${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}:${pad(d.getUTCSeconds())}`;
}

function Icon({size = 28, children}: {size?: number; children: ReactNode}) {
    return (
        <svg width={size} height={size} viewBox="0 0 24 24" className="w-full" fill="currentColor" aria-hidden="true">
            {children}
        </svg>
    );
}

const PlayIcon = () => (
    <Icon>
        <path d="M7 4.5v15l12-7.5z" />
    </Icon>
);

// Play continuously: two large play triangles, the front one overlapping the back one, down and to the right, with
// the key's colour around it to part them
const PlayContinuousIcon = () => (
    <Icon size={38}>
        <path d="M4 1v15.5L17 8.75z" />
        <path d="M8 7v15.5L21 14.75z" stroke="#D1D5DC" strokeWidth="1.5" strokeLinejoin="round" />
    </Icon>
);

const PauseIcon = () => (
    <Icon>
        <rect x="6" y="4.5" width="4" height="15" />
        <rect x="14" y="4.5" width="4" height="15" />
    </Icon>
);

const StopIcon = () => (
    <Icon>
        <rect x="6" y="6" width="12" height="12" />
    </Icon>
);

export default PlaybackPage;
