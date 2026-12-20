import {useVscsStore} from "../../lib/store.ts";
import {Checkbox, Column, Help, Stepper, setSayAgain} from "./SayAgainControls.tsx";

// The Play Back tab: how Say Again replays calls, and how long it keeps them. The keybinds are not here: they are set
// in vatSys's Keyboard window, with vatSys's own.
function PlayBackSettings() {
    const settings = useVscsStore(state => state.sayAgainSettings);

    if (settings === undefined) return null;

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Replay">
                <Stepper
                    label="Volume"
                    value={`${settings.volumePercent}%`}
                    onDown={
                        settings.volumePercent > 0
                            ? () => setSayAgain({volumePercent: settings.volumePercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.volumePercent < 200
                            ? () => setSayAgain({volumePercent: settings.volumePercent + 10})
                            : undefined
                    }
                />
                <Stepper
                    label="Speed"
                    value={`${settings.speedPercent}%`}
                    onDown={
                        settings.speedPercent > 100
                            ? () => setSayAgain({speedPercent: settings.speedPercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.speedPercent < 200
                            ? () => setSayAgain({speedPercent: settings.speedPercent + 10})
                            : undefined
                    }
                />
                <Checkbox
                    label="Stop a replay as soon as a new call comes in"
                    checked={settings.stopOnNewCall}
                    onChange={value => setSayAgain({stopOnNewCall: value})} />
                <Checkbox
                    label="Highlight the calls of the pilot selected on the radar"
                    checked={settings.highlightSelectedPilot}
                    onChange={value => setSayAgain({highlightSelectedPilot: value})} />
            </Column>
            <Column heading="Recording" last>
                <Stepper
                    label="Keep transmissions"
                    value={`${settings.retentionMinutes} min`}
                    onDown={
                        settings.retentionMinutes > 1
                            ? () => setSayAgain({retentionMinutes: settings.retentionMinutes - 1})
                            : undefined
                    }
                    onUp={
                        settings.retentionMinutes < 5
                            ? () => setSayAgain({retentionMinutes: settings.retentionMinutes + 1})
                            : undefined
                    } />
                <Stepper
                    label="Keep calls"
                    value={`${settings.coordRetentionMinutes} min`}
                    onDown={
                        settings.coordRetentionMinutes > 1
                            ? () => setSayAgain({coordRetentionMinutes: settings.coordRetentionMinutes - 1})
                            : undefined
                    }
                    onUp={
                        settings.coordRetentionMinutes < 10
                            ? () => setSayAgain({coordRetentionMinutes: settings.coordRetentionMinutes + 1})
                            : undefined
                    } />
                <Help>The Replay Last and Replay Coord keybinds are in vatSys's Keyboard settings.</Help>
            </Column>
        </div>
    );
}

export default PlayBackSettings;
