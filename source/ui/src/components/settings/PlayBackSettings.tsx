import {changePlaybackSettings, useVscsStore} from "../../lib/store.ts";
import type {PlaybackSettings} from "../../lib/types.ts";
import {Checkbox, Column, Help, Stepper} from "./SettingsControls.tsx";

const setPlayback = (change: Partial<PlaybackSettings>) => void changePlaybackSettings(change);

// The Play Back tab: how calls are replayed, and how long they are kept. The keybinds are not here: they are set
// in vatSys's Keyboard window, with vatSys's own.
function PlayBackSettings() {
    const settings = useVscsStore(state => state.playbackSettings);

    if (settings === undefined) return null;

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Replay">
                <Stepper
                    label="Volume"
                    value={`${settings.volumePercent}%`}
                    onDown={
                        settings.volumePercent > 0
                            ? () => setPlayback({volumePercent: settings.volumePercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.volumePercent < 200
                            ? () => setPlayback({volumePercent: settings.volumePercent + 10})
                            : undefined
                    }
                />
                <Stepper
                    label="Speed"
                    value={`${settings.speedPercent}%`}
                    onDown={
                        settings.speedPercent > 100
                            ? () => setPlayback({speedPercent: settings.speedPercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.speedPercent < 200
                            ? () => setPlayback({speedPercent: settings.speedPercent + 10})
                            : undefined
                    }
                />
                <Checkbox
                    label="Stop a replay when a transmission is received, or someone speaks on a line"
                    checked={settings.stopOnNewAudio}
                    onChange={value => setPlayback({stopOnNewAudio: value})} />
                <Checkbox
                    label="Highlight the transmissions of the pilot selected on the radar"
                    checked={settings.highlightSelectedPilot}
                    onChange={value => setPlayback({highlightSelectedPilot: value})} />
            </Column>
            <Column heading="Recording" last>
                <Stepper
                    label="Keep transmissions"
                    value={`${settings.retentionMinutes} min`}
                    onDown={
                        settings.retentionMinutes > 1
                            ? () => setPlayback({retentionMinutes: settings.retentionMinutes - 1})
                            : undefined
                    }
                    onUp={
                        settings.retentionMinutes < 5
                            ? () => setPlayback({retentionMinutes: settings.retentionMinutes + 1})
                            : undefined
                    } />
                <Stepper
                    label="Keep calls"
                    value={`${settings.coordRetentionMinutes} min`}
                    onDown={
                        settings.coordRetentionMinutes > 1
                            ? () => setPlayback({coordRetentionMinutes: settings.coordRetentionMinutes - 1})
                            : undefined
                    }
                    onUp={
                        settings.coordRetentionMinutes < 10
                            ? () => setPlayback({coordRetentionMinutes: settings.coordRetentionMinutes + 1})
                            : undefined
                    } />
                <Help>The Replay Last and Replay Coord keybinds are in vatSys's Keyboard settings.</Help>
            </Column>
        </div>
    );
}

export default PlayBackSettings;
