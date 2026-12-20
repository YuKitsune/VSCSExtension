import {clsx} from "clsx";
import {type ReactNode, useEffect, useRef, useState} from "react";
import Button from "../components/Button.tsx";
import CloseButton from "../components/CloseButton.tsx";
import {
    playContinuous,
    playNext,
    playPause,
    playPrevious,
    skip,
    stopPlayback,
    useVscsStore,
} from "../lib/store.ts";
import type {SayAgainCall, SayAgainRow, SayAgainState} from "../lib/types.ts";

// Say Again's PLAY BACK list, a menu over the main area framed as the settings are: the calls kept on the frequencies
// and lines, newest first, with the vacs playback page's columns (docs.vacs.network/interface/playback): Rx, Tx or the
// line, the time (UTC), the length in seconds, and who | where. A row is chosen with a press, and played with the keys
// along the bottom, or with a double press. The UI does not scroll: the list shows the rows that fit, a page at a time,
// with keys to go a page newer or older.
function PlaybackPage() {
    const sayAgain = useVscsStore(state => state.sayAgain);
    const rows = useVscsStore(state => state.sayAgainCalls);
    const retention = useVscsStore(state => state.sayAgainSettings?.retentionMinutes);
    const [chosen, setChosen] = useState<number>();
    const list = useRowsThatFit();
    const [page, setPage] = useState(0);

    const playback = sayAgain?.playback ?? null;
    // A chosen call that is no longer kept is forgotten
    const chosenId = rows.some(r => r.call?.id === chosen) ? chosen : undefined;
    // The keys act on the chosen call, else the one playing, else (in the extension) the newest
    const target = chosenId ?? playback?.callId;
    const playing = playback !== null && !playback.paused;

    const pages = Math.max(1, Math.ceil(rows.length / list.rows));
    const shown = Math.min(page, pages - 1);
    const pageRows = rows.slice(shown * list.rows, (shown + 1) * list.rows);

    // A call that starts playing (Previous, Next, continuous play) brings its page into view
    const playingId = playback?.callId;
    useEffect(() => {
        if (playingId === undefined) return;
        const at = useVscsStore.getState().sayAgainCalls.findIndex(r => r.call?.id === playingId);
        if (at >= 0) setPage(Math.floor(at / list.rows));
    }, [playingId, list.rows]);

    return (
        <div className="h-full w-full bg-blue-700 px-2 pb-2 flex flex-col rounded-sm">
            <p className="w-full text-white bg-blue-700 font-semibold text-center">Play back</p>
            <div className="w-full grow min-h-0 rounded-b-sm bg-[#B5BBC6] flex flex-col">
                {sayAgain !== undefined && <CallOuts state={sayAgain} rows={rows} />}
                <div ref={list.ref} className="w-full grow min-h-0 overflow-hidden border-y-2 border-zinc-200">
                    {sayAgain?.available === false ? (
                        <Notice>Say Again is off: {sayAgain.disabledReason}</Notice>
                    ) : rows.length === 0 ? (
                        <Notice>
                            No calls yet. Calls on your frequencies and lines are kept here for{" "}
                            {retention ?? 5} minutes.
                        </Notice>
                    ) : (
                        pageRows.map((row, i) => (
                            <Row
                                key={row.call?.id ?? `${row.kind}-${row.atUtc}-${i}`}
                                row={row}
                                state={sayAgain}
                                chosen={row.call !== null && row.call.id === chosenId}
                                onChoose={setChosen}
                            />
                        ))
                    )}
                </div>
                <div className="h-20 w-full shrink-0 flex flex-row gap-2 justify-end p-2 [&>button]:h-full">
                    <Button
                        color="gray"
                        className="w-16"
                        disabled={shown === 0}
                        title="A page of newer calls"
                        onClick={() => setPage(shown - 1)}
                    >
                        <UpIcon />
                    </Button>
                    <p className="w-14 self-center text-center font-semibold tabular-nums">
                        {shown + 1}/{pages}
                    </p>
                    <Button
                        color="gray"
                        className="w-16"
                        disabled={shown >= pages - 1}
                        title="A page of older calls"
                        onClick={() => setPage(shown + 1)}
                    >
                        <DownIcon />
                    </Button>
                    <div className="grow" />
                    <Button
                        color="gray"
                        className="w-20"
                        title={playing ? "Pause" : "Play the chosen call, or the newest"}
                        onClick={() => void playPause(target)}
                    >
                        {playing ? <PauseIcon /> : <PlayIcon />}
                    </Button>
                    <Button color="gray" className="w-16" title="Stop" onClick={() => void stopPlayback()}>
                        <StopIcon />
                    </Button>
                    <Button
                        color="gray"
                        className="w-16"
                        title="Previous: one call older"
                        onClick={() => void playPrevious(target)}
                    >
                        <PreviousIcon />
                    </Button>
                    <Button
                        color="gray"
                        className="w-16"
                        title="Next: one call newer"
                        onClick={() => void playNext(target)}
                    >
                        <NextIcon />
                    </Button>
                    <Button
                        color={playback?.continuous ? "blue" : "cyan"}
                        className="w-16"
                        title="Continuous: play on into the newer calls"
                        onClick={() => void playContinuous(target)}
                    >
                        CONT
                    </Button>
                    <Button
                        color="gray"
                        className="w-16"
                        softDisabled={playback === null}
                        title="Back 1 second"
                        onClick={() => void skip(-1)}
                    >
                        −1 s
                    </Button>
                    <Button
                        color="gray"
                        className="w-16"
                        softDisabled={playback === null}
                        title="Forward 1 second"
                        onClick={() => void skip(1)}
                    >
                        +1 s
                    </Button>
                    <CloseButton />
                </div>
            </div>
        </div>
    );
}

// The newest call from someone else on a frequency, and the pilot selected on the radar, whose calls are highlighted
function CallOuts({state, rows}: {state: SayAgainState; rows: SayAgainRow[]}) {
    const pilot = state.selectedPilot;
    const highlight = pilot !== null && state.highlightSelectedPilot;
    const pilotCalls = pilot === null ? 0 : rows.filter(r => r.call !== null && isFrom(r.call, pilot.callsign)).length;

    return (
        <div className="w-full shrink-0 flex flex-row gap-2 p-2 font-semibold">
            <div className="flex-1 min-w-0 px-2 py-1 bg-gray-200 border border-gray-700 truncate">
                <span className="text-gray-700">LAST TX</span>{" "}
                {state.lastTx === null
                    ? "—"
                    : `${state.lastTx.who} · ${state.lastTx.where} · ${clockTime(state.lastTx.endUtc)}`}
            </div>
            <div
                className={clsx(
                    "flex-1 min-w-0 px-2 py-1 border truncate",
                    highlight ? "bg-[#ffdf9e] border-yellow-700" : "bg-gray-200 border-gray-700",
                )}
                title={pilot?.name ?? undefined}
            >
                <span className={highlight ? "text-yellow-900" : "text-gray-700"}>SELECTED</span>{" "}
                {pilot === null ? "—" : `${pilot.callsign} · ${pilotCalls} ${pilotCalls === 1 ? "call" : "calls"}`}
            </div>
        </div>
    );
}

/** A row's height: h-10. */
const ROW_REM = 2.5;

/** The list's box, and how many rows fit in it. */
function useRowsThatFit() {
    const ref = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    return {ref, rows: height > 0 ? Math.max(1, Math.floor(height / (ROW_REM * rem))) : 10};
}

const COLUMNS = "grid grid-cols-[5.5rem_6.5rem_3.5rem_minmax(0,1fr)] items-center";

function Row(props: {
    row: SayAgainRow;
    state: SayAgainState | undefined;
    chosen: boolean;
    onChoose: (id: number) => void;
}) {
    const {row, state} = props;

    if (row.call === null) {
        return (
            <div className="h-10 px-2 flex items-center justify-center border-b border-gray-500 text-gray-700 font-semibold">
                {row.kind === "away" ? "Away from Keyboard" : "Back at Keyboard"} {zuluTime(row.atUtc)}
            </div>
        );
    }

    const call = row.call;
    const playback = state?.playback?.callId === call.id ? state.playback : null;
    const pilot = state?.highlightSelectedPilot ? state.selectedPilot : null;
    const highlighted = pilot !== null && pilot !== undefined && isFrom(call, pilot.callsign);
    const progress = playback !== null && playback.lengthSeconds > 0 ? playback.positionSeconds / playback.lengthSeconds : 0;

    return (
        <div
            className={clsx(
                COLUMNS,
                "relative h-10 px-2 border-b border-gray-500 font-semibold cursor-pointer",
                playback !== null ? "bg-[#5B95F9]" : highlighted && "bg-[#ffdf9e]",
                props.chosen && "outline outline-2 -outline-offset-2 outline-black",
                call.silent && "text-gray-600 cursor-default",
            )}
            title={call.silent ? "Nobody spoke on this call" : undefined}
            onClick={() => props.onChoose(call.id)}
            onDoubleClick={() => !call.silent && void playPause(call.id)}
        >
            <span>{kind(call)}</span>
            <span className="tabular-nums">{clockTime(call.startUtc)}</span>
            <span className="tabular-nums">{call.silent ? "–" : Math.max(1, Math.round(call.durationSeconds))}</span>
            <span className="truncate">
                {who(call)} | {where(call)}
                {(call.overYou || call.blocked) && <span className="ml-2 text-red-700">BLOCKED</span>}
            </span>
            {playback !== null && (
                <div
                    className="absolute left-0 bottom-0 h-1 bg-blue-900"
                    style={{width: `${Math.min(100, progress * 100)}%`}}
                />
            )}
        </div>
    );
}

function Notice({children}: {children: ReactNode}) {
    return <p className="h-full p-4 flex items-center justify-center text-center text-slate-700">{children}</p>;
}

const kind = (call: SayAgainCall) => (call.direction === "rx" ? "Rx" : call.direction === "tx" ? "Tx" : (call.line ?? "Coord"));

function who(call: SayAgainCall) {
    if (call.direction === "tx") return "You";
    return call.callsigns.length > 0 ? call.callsigns.join(", ") : "?";
}

const where = (call: SayAgainCall) =>
    call.direction === "coord" ? (call.line ?? "Coord") : (call.frequencyHz / 1_000_000).toFixed(3);

/** A frequency call from this pilot. */
const isFrom = (call: SayAgainCall, callsign: string) =>
    call.direction === "rx" && call.callsigns.some(c => c.toUpperCase() === callsign.toUpperCase());

/** The extension sends UTC times; one without a zone is read as UTC too, not local time. */
function parseUtc(iso: string): Date {
    return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(iso) ? iso : `${iso}Z`);
}

const pad = (n: number) => n.toString().padStart(2, "0");

/** "0431:12", UTC. */
function clockTime(iso: string) {
    const d = parseUtc(iso);
    return `${pad(d.getUTCHours())}${pad(d.getUTCMinutes())}:${pad(d.getUTCSeconds())}`;
}

/** "0402Z", for the AFK markers. */
function zuluTime(iso: string) {
    const d = parseUtc(iso);
    return `${pad(d.getUTCHours())}${pad(d.getUTCMinutes())}Z`;
}

function Icon({children}: {children: ReactNode}) {
    return (
        <svg width="28" height="28" viewBox="0 0 24 24" className="w-full" fill="black" aria-hidden="true">
            {children}
        </svg>
    );
}

const PlayIcon = () => (
    <Icon>
        <path d="M7 4.5v15l12-7.5z" />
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
        <rect x="5.5" y="5.5" width="13" height="13" />
    </Icon>
);

const PreviousIcon = () => (
    <Icon>
        <rect x="4.5" y="5" width="3" height="14" />
        <path d="M19.5 5v14L8.5 12z" />
    </Icon>
);

const UpIcon = () => (
    <Icon>
        <path d="M12 6l8 11H4z" />
    </Icon>
);

const DownIcon = () => (
    <Icon>
        <path d="M12 18L4 7h16z" />
    </Icon>
);

const NextIcon = () => (
    <Icon>
        <rect x="16.5" y="5" width="3" height="14" />
        <path d="M4.5 5v14l11-7z" />
    </Icon>
);

export default PlaybackPage;
