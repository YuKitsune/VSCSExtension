import {clsx} from "clsx";
import type {ReactNode} from "react";
import {changeSayAgainSettings, useVscsStore} from "../lib/store.ts";
import {REPEAT_OFF, RESUME_NEVER, type SayAgainSettings} from "../lib/types.ts";
import Button from "./Button.tsx";
import SectionHeading from "./settings/SectionHeading.tsx";

// Say Again's settings: the Say Again tab of the settings menu, in its style, with steppers like the zoom's and keys
// that are blue while on. It fits without scrolling: the steppers and keys grow into the room there is, up to a size,
// and shrink to their smallest in a small window. The extension keeps each value in its range and saves it. The keybinds are not here: they are set in vatSys's Keyboard window, with vatSys's own.
function SayAgainSettingsSection() {
    const settings = useVscsStore(state => state.sayAgainSettings);
    const status = useVscsStore(state => state.sayAgain?.status);

    if (settings === undefined) return null;

    const set = (change: Partial<SayAgainSettings>) => void changeSayAgainSettings(change);

    return (
        <div className="h-full w-full flex flex-row overflow-hidden">
            <Column heading="Replay">
                <Stepper
                    label="Volume"
                    value={`${settings.volumePercent}%`}
                    onDown={settings.volumePercent > 0 ? () => set({volumePercent: settings.volumePercent - 10}) : undefined}
                    onUp={settings.volumePercent < 200 ? () => set({volumePercent: settings.volumePercent + 10}) : undefined}
                />
                <Stepper
                    label="Speed"
                    value={`${settings.speedPercent}%`}
                    onDown={settings.speedPercent > 100 ? () => set({speedPercent: settings.speedPercent - 10}) : undefined}
                    onUp={settings.speedPercent < 200 ? () => set({speedPercent: settings.speedPercent + 10}) : undefined}
                />
                <Stepper
                    label="Keep calls"
                    value={`${settings.retentionMinutes} min`}
                    onDown={settings.retentionMinutes > 1 ? () => set({retentionMinutes: settings.retentionMinutes - 1}) : undefined}
                    onUp={settings.retentionMinutes < 5 ? () => set({retentionMinutes: settings.retentionMinutes + 1}) : undefined}
                />
                <Stepper
                    label="Keep line calls"
                    value={`${settings.coordRetentionMinutes} min`}
                    onDown={
                        settings.coordRetentionMinutes > 1
                            ? () => set({coordRetentionMinutes: settings.coordRetentionMinutes - 1})
                            : undefined
                    }
                    onUp={
                        settings.coordRetentionMinutes < 10
                            ? () => set({coordRetentionMinutes: settings.coordRetentionMinutes + 1})
                            : undefined
                    }
                />
                <Keys>
                    <Toggle
                        on={settings.stopOnNewCall}
                        title="Stop a replay as soon as a new call comes in"
                        onClick={() => set({stopOnNewCall: !settings.stopOnNewCall})}
                    >
                        Stop on
                        <br />
                        new call
                    </Toggle>
                    <Toggle
                        on={settings.highlightSelectedPilot}
                        title="Highlight the calls of the pilot selected on the radar"
                        onClick={() => set({highlightSelectedPilot: !settings.highlightSelectedPilot})}
                    >
                        Highlight
                        <br />
                        selected
                    </Toggle>
                </Keys>
            </Column>
            <Column heading="Alerts">
                <Keys lines={2}>
                    <Toggle
                        on={settings.overYouAlert}
                        title="Catch a station calling on your frequency while you transmit, and keep the call"
                        onClick={() => set({overYouAlert: !settings.overYouAlert})}
                    >
                        Blocked
                    </Toggle>
                    <Toggle
                        on={settings.overYouUi}
                        disabled={!settings.overYouAlert}
                        title="BLOCKED on the SAY AGAIN key, and the frequency flashing red"
                        onClick={() => set({overYouUi: !settings.overYouUi})}
                    >
                        Blocked
                        <br />
                        UI
                    </Toggle>
                    <Toggle
                        on={settings.overYouTone}
                        disabled={!settings.overYouAlert}
                        title="A tone when you're blocked"
                        onClick={() => set({overYouTone: !settings.overYouTone})}
                    >
                        Blocked
                        <br />
                        Tone
                    </Toggle>
                    <Toggle
                        on={false}
                        disabled={!settings.overYouAlert || !settings.overYouTone}
                        title="When the Blocked tone plays: as soon as you're blocked, or when you release PTT"
                        onClick={() => set({overYouToneDuring: !settings.overYouToneDuring})}
                    >
                        Tone:
                        <br />
                        {settings.overYouToneDuring ? "During" : "After"}
                    </Toggle>
                    <Toggle
                        on={settings.handoffAlert}
                        title="Tones for a handoff to you, and your handoff accepted or refused"
                        onClick={() => set({handoffAlert: !settings.handoffAlert})}
                    >
                        Handoff
                        <br />
                        alert
                    </Toggle>
                </Keys>
                <Stepper
                    label="Handoff repeat"
                    value={settings.handoffRepeatSeconds <= REPEAT_OFF ? "Off" : `${settings.handoffRepeatSeconds} s`}
                    onDown={
                        settings.handoffRepeatSeconds > REPEAT_OFF
                            ? () => set({handoffRepeatSeconds: settings.handoffRepeatSeconds - 1})
                            : undefined
                    }
                    onUp={
                        settings.handoffRepeatSeconds < 10
                            ? () => set({handoffRepeatSeconds: settings.handoffRepeatSeconds + 1})
                            : undefined
                    }
                />
                <Stepper
                    label="Alert volume"
                    value={`${settings.handoffVolumePercent}%`}
                    onDown={
                        settings.handoffVolumePercent > 0
                            ? () => set({handoffVolumePercent: settings.handoffVolumePercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.handoffVolumePercent < 100
                            ? () => set({handoffVolumePercent: settings.handoffVolumePercent + 10})
                            : undefined
                    }
                />
            </Column>
            <Column heading="Media" last>
                <Keys>
                    <Toggle
                        on={settings.pauseMedia}
                        title="Pause other apps' media (Spotify, a browser) while the radio is busy"
                        onClick={() => set({pauseMedia: !settings.pauseMedia})}
                    >
                        Pause
                        <br />
                        media
                    </Toggle>
                    <Toggle
                        on={settings.duckDiscord}
                        title="Lower Discord's volume while the radio is busy"
                        onClick={() => set({duckDiscord: !settings.duckDiscord})}
                    >
                        Duck
                        <br />
                        Discord
                    </Toggle>
                </Keys>
                <Stepper
                    label="Resume after"
                    value={settings.mediaResumeSeconds >= RESUME_NEVER ? "Never" : `${settings.mediaResumeSeconds} s`}
                    onDown={
                        settings.mediaResumeSeconds > 1
                            ? () => set({mediaResumeSeconds: settings.mediaResumeSeconds - 1})
                            : undefined
                    }
                    onUp={
                        settings.mediaResumeSeconds < RESUME_NEVER
                            ? () => set({mediaResumeSeconds: settings.mediaResumeSeconds + 1})
                            : undefined
                    }
                />
                <Stepper
                    label="Duck by"
                    value={`${settings.duckPercent}%`}
                    onDown={settings.duckPercent > 10 ? () => set({duckPercent: settings.duckPercent - 10}) : undefined}
                    onUp={settings.duckPercent < 100 ? () => set({duckPercent: settings.duckPercent + 10}) : undefined}
                />
                <p className="shrink-0 text-sm">
                    The Replay Last and Replay Coord keybinds are in vatSys's Keyboard settings.
                </p>
                {status !== undefined && status.length > 0 && (
                    <div className="shrink-0 text-sm text-slate-700">
                        {status.map(line => (
                            <p key={line} className="truncate" title={line}>
                                {line}
                            </p>
                        ))}
                    </div>
                )}
            </Column>
        </div>
    );
}

// A section, headed as the settings menu's are
function Column({heading, last = false, children}: {heading: string; last?: boolean; children: ReactNode}) {
    return (
        <div className={clsx("h-full flex-1 min-w-0 flex flex-col", !last && "border-r-2 border-zinc-200")}>
            <SectionHeading>{heading}</SectionHeading>
            <div className="grow min-h-0 px-3 py-3 flex flex-col gap-2">{children}</div>
        </div>
    );
}

// A row of keys, growing with the room there is. Keys that wrap onto more lines share its height.
function Keys({lines = 1, children}: {lines?: number; children: ReactNode}) {
    return (
        <div
            className="flex-1 min-h-fit flex flex-row flex-wrap content-stretch gap-2"
            style={{maxHeight: `${lines * 5 + (lines - 1) * 0.5}rem`}}
        >
            {children}
        </div>
    );
}

// A key that turns something on or off: blue while on, as the vacs client shows a key that is on
function Toggle(props: {on: boolean; disabled?: boolean; title: string; onClick: () => void; children: ReactNode}) {
    return (
        <Button
            color={props.on && !props.disabled ? "blue" : "cyan"}
            className={clsx("min-h-12 w-24 text-sm", props.disabled && "text-slate-500")}
            disabled={props.disabled}
            title={props.title}
            onClick={props.onClick}
        >
            <p>{props.children}</p>
        </Button>
    );
}

// A value with − and + keys, like the zoom's. A key without its handler is at the end of the range.
function Stepper(props: {label: string; value: string; onDown?: () => void; onUp?: () => void}) {
    return (
        <div className="flex-1 min-h-10 max-h-20 flex flex-row items-center gap-2 [&>button]:self-stretch">
            <p className="w-24 shrink-0 text-sm font-semibold leading-4">{props.label}</p>
            <Button color="gray" className="w-12 text-xl" disabled={props.onDown === undefined} onClick={props.onDown}>
                −
            </Button>
            <p className="w-16 text-center font-semibold whitespace-nowrap">{props.value}</p>
            <Button color="gray" className="w-12 text-xl" disabled={props.onUp === undefined} onClick={props.onUp}>
                +
            </Button>
        </div>
    );
}

export default SayAgainSettingsSection;
