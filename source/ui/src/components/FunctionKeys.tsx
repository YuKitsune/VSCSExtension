import {clsx} from "clsx";
import mission from "../assets/mission.svg";
import wrenchAndDriver from "../assets/wrench-and-driver.svg";
import {callsigns, frequencies, positions} from "../lib/recordings.ts";
import type {Recording} from "../lib/types.ts";
import {
    closeMenu,
    coupleFrequencies,
    isDesktopWindow,
    openMenu,
    pausePlayback,
    playLatest,
    resumePlayback,
    sendAllAudioToSpeaker,
    setAfk,
    setMini,
    setMuteInput,
    setSpeakerTones,
    stopSendingAllAudioToSpeaker,
    uncoupleFrequencies,
    useVscsStore,
} from "../lib/store.ts";
import Button from "./Button.tsx";

// The top row of keys from the vacs client (components/FunctionKeys.tsx), with vatSys's Mute Input, Speaker Tones and
// All to Speaker (SPEAKER ALL) in place of its SUITE PICKUP and TRANS, MINI in place of CONF (on other devices, a
// refresh key first instead), and CPL (cross-coupling) in place of SPLIT. The audio, MINI, refresh, CPL, settings, AFK,
// PLAY BACK and SAY AGAIN keys work: the other functions do not exist for vatSys lines yet, so their keys are shown
// disabled, as VACS shows the ones it does not have.
function FunctionKeys() {
    const menu = useVscsStore(state => state.menu);

    return (
        <div className="h-20 w-full flex flex-row gap-2 justify-between py-2 [&>button]:shrink-0">
            {/* On other devices, a key to reload the page in place of MINI, which only the vatSys window has */}
            {!isDesktopWindow && <RefreshKey />}
            <Button color="cyan" className="text-slate-400" disabled>
                PRIO
            </Button>
            {isDesktopWindow && <MiniKey />}
            <MuteInputKey />
            <SpeakerTonesKey />
            <SpeakerAllKey />
            <AfkKey />
            <PlayBackKey />
            <SayAgainKey />
            <CrossCouplingKey />
            <Button
                color={menu === "settings" ? "selected" : "cyan"}
                className="h-full flex justify-center items-center"
                onClick={() => (menu === "settings" ? closeMenu() : openMenu("settings"))}
            >
                <img src={wrenchAndDriver} alt="Settings" className="h-12 w-12" draggable={false} />
            </Button>
            <Button color="cyan" className="h-full flex justify-center items-center" disabled>
                <img src={mission} alt="Mission" className="h-14 w-14 opacity-50" draggable={false} />
            </Button>
        </div>
    );
}

// Reloads the page, as the real console's refresh key, for a browser on another device (a tablet has no reload key)
function RefreshKey() {
    return (
        <Button color="cyan" className="h-full flex justify-center items-center" onClick={() => window.location.reload()}>
            <svg
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="2.25"
                strokeLinecap="round"
                strokeLinejoin="round"
                className="h-10 w-10 text-blue-700"
            >
                <title>Refresh</title>
                <path d="M20 11a8 8 0 0 0-14.5-4.5L4 8" />
                <path d="M4 3v5h5" />
                <path d="M4 13a8 8 0 0 0 14.5 4.5L20 16" />
                <path d="M20 21v-5h-5" />
            </svg>
        </Button>
    );
}

// Shrinks the vatSys window to one key (MiniPage), with a key to maximise it again. Only the vatSys window shows it: a
// browser cannot be shrunk.
function MiniKey() {
    const linked = useVscsStore(state => state.linked);

    return (
        <Button
            color="cyan"
            className={clsx(!linked && "text-slate-400")}
            disabled={!linked}
            onClick={() => void setMini(true)}
        >
            MINI
        </Button>
    );
}

// Mutes the microphone, as vatSys's Mute Input key: selected while muted
function MuteInputKey() {
    const on = useVscsStore(state => state.audioOptions.muteInput);
    const linked = useVscsStore(state => state.linked);

    return (
        <Button
            color={on ? "selected" : "cyan"}
            className={clsx(!linked && "text-slate-400")}
            disabled={!linked}
            onClick={() => void setMuteInput(!on)}
        >
            <p>
                MUTE
                <br />
                INPUT
            </p>
        </Button>
    );
}

// Plays the VSCS's tones on the speaker too, as vatSys's Speaker Tones key: selected while on
function SpeakerTonesKey() {
    const on = useVscsStore(state => state.audioOptions.speakerTones);
    const linked = useVscsStore(state => state.linked);

    return (
        <Button
            color={on ? "selected" : "cyan"}
            className={clsx(!linked && "text-slate-400")}
            disabled={!linked}
            onClick={() => void setSpeakerTones(!on)}
        >
            <p>
                SPEAKER
                <br />
                TONES
            </p>
        </Button>
    );
}

// Plays all the VSCS's audio on the speaker too, not only its tones, as vatSys's All to Speaker: selected while on
function SpeakerAllKey() {
    const isOn = useVscsStore(state => state.audioOptions.isAllAudioOnSpeaker);
    const linked = useVscsStore(state => state.linked);

    return (
        <Button
            color={isOn ? "selected" : "cyan"}
            className={clsx(!linked && "text-slate-400")}
            disabled={!linked}
            onClick={() => void (isOn ? stopSendingAllAudioToSpeaker() : sendAllAudioToSpeaker())}
        >
            <p>
                SPEAKER
                <br />
                ALL
            </p>
        </Button>
    );
}

// Cross-coupling, for every frequency, as vatSys has it: selected while on. The extension turns it on when it starts.
function CrossCouplingKey() {
    const isOn = useVscsStore(state => state.isCrossCouplingOn);
    const linked = useVscsStore(state => state.linked);

    return (
        <Button
            color={isOn ? "selected" : "cyan"}
            className={clsx(!linked && "text-slate-400")}
            disabled={!linked}
            onClick={() => void (isOn ? uncoupleFrequencies() : coupleFrequencies())}
        >
            CPL
        </Button>
    );
}

// AFK (away from keyboard): selected while on. Turning it on and off marks the PLAY BACK list ("Away from Keyboard 0402Z").
function AfkKey() {
    const afk = useVscsStore(state => state.afk.on);

    return (
        <Button
            color={afk ? "selected" : "cyan"}
            onClick={() => void setAfk(!afk)}
        >
            AFK
        </Button>
    );
}

// Opens the list of recordings, as a menu over the main area. Selected while open.
function PlayBackKey() {
    const menu = useVscsStore(state => state.menu);
    const usable = useVscsStore(state => state.playback !== undefined);

    return (
        <Button
            color={menu === "playback" ? "selected" : "cyan"}
            className={clsx("h-full", !usable && "text-slate-400")}
            disabled={!usable}
            onClick={() => (menu === "playback" ? closeMenu() : openMenu("playback"))}
        >
            <p>
                PLAY
                <br />
                BACK
            </p>
        </Button>
    );
}

// Plays the newest transmission received; pressed again, pauses, then resumes. While replaying it shows
// who and where in the receiving colour. A block shows on the frequency's key, not here. The UI has no right
// click, so PLAY BACK's Stop key stops a replay.
function SayAgainKey() {
    const state = useVscsStore(state => state.playback);
    const usable = state?.available === true;
    const playback = state?.playing ?? null;

    let color: "cyan" | "cornflower" = "cyan";
    let label = (
        <p>
            SAY
            <br />
            AGAIN
        </p>
    );

    if (playback !== null) {
        color = "cornflower";
        label = (
            <p className="text-sm leading-4 break-all">
                {speaker(playback.recording)}
                <br />
                {channel(playback.recording)}
            </p>
        );
    }

    return (
        <Button
            color={color}
            className={clsx("overflow-hidden", !usable && "text-slate-400")}
            disabled={!usable}
            onClick={() =>
                void (playback === null ? playLatest() : playback.paused ? resumePlayback() : pausePlayback())
            }
        >
            {label}
        </Button>
    );
}

/** Who it was: "You", the pilot, or the controllers on a line call. */
function speaker(recording: Recording) {
    if (recording.direction === "tx") return "You";
    if (recording.direction === "coord") return positions(recording).join(", ") || "?";
    return callsigns(recording)[0] ?? "?";
}

/** The frequencies in MHz ("118.500 + 124.200"), or the line: "Hotline", "Coldline" or "Coord". */
const channel = (recording: Recording) =>
    recording.direction === "coord" ? (recording.line ?? "Coord") : frequencies(recording);

export default FunctionKeys;
