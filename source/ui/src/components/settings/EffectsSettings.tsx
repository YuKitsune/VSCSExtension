import {changeEffectsSettings, useVscsStore} from "../../lib/store.ts";
import {type EffectsSettings as Effects, RESUME_NEVER} from "../../lib/types.ts";
import {Checkbox, Column, Help, Stepper} from "./SettingsControls.tsx";

const setEffects = (change: Partial<Effects>) => void changeEffectsSettings(change);

// The Effects tab: what happens to other apps' audio while the radio is busy, and the mains background noise
function EffectsSettings() {
    const settings = useVscsStore(state => state.effectsSettings);

    if (settings === undefined) return null;

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Media">
                <Checkbox
                    label="Pause media playback from other apps' during transmissions"
                    checked={settings.pauseMedia}
                    onChange={value => setEffects({pauseMedia: value})}
                >
                    
                </Checkbox>
                <Stepper
                    label="Resume after"
                    value={settings.mediaResumeSeconds >= RESUME_NEVER ? "Never" : `${settings.mediaResumeSeconds} s`}
                    disabled={!settings.pauseMedia}
                    onDown={
                        settings.mediaResumeSeconds > 1
                            ? () => setEffects({mediaResumeSeconds: settings.mediaResumeSeconds - 1})
                            : undefined
                    }
                    onUp={
                        settings.mediaResumeSeconds < RESUME_NEVER
                            ? () => setEffects({mediaResumeSeconds: settings.mediaResumeSeconds + 1})
                            : undefined
                    } />
            </Column>
            <Column heading="Discord">
                <Checkbox
                    label="Lower Discord's volume during transmissions"
                    checked={settings.duckDiscord}
                    onChange={value => setEffects({duckDiscord: value})} />
                <Stepper
                    label="Reduce volume by"
                    value={`${settings.duckPercent}%`}
                    disabled={!settings.duckDiscord}
                    onDown={
                        settings.duckPercent > 10
                            ? () => setEffects({duckPercent: settings.duckPercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.duckPercent < 100
                            ? () => setEffects({duckPercent: settings.duckPercent + 10})
                            : undefined
                    }/>
            </Column>
            <Column heading="Transmissions" last>
                <Checkbox
                    label="Mains background noise"
                    checked={settings.mainsNoise}
                    onChange={value => setEffects({mainsNoise: value})}
                >
                    <Help>A faint mains hum in your frequency transmissions, as on a real console.</Help>
                </Checkbox>
            </Column>
        </div>
    );
}

export default EffectsSettings;
