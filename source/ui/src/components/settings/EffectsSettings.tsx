import {useVscsStore} from "../../lib/store.ts";
import {RESUME_NEVER} from "../../lib/types.ts";
import {Checkbox, Column, Stepper, setSayAgain} from "./SayAgainControls.tsx";

// The Effects tab: what Say Again does to other apps' audio while the radio is busy
function EffectsSettings() {
    const settings = useVscsStore(state => state.sayAgainSettings);

    if (settings === undefined) return null;

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Media">
                <Checkbox
                    label="Pause media playback from other apps' during transmissions"
                    checked={settings.pauseMedia}
                    onChange={value => setSayAgain({pauseMedia: value})}
                >
                    
                </Checkbox>
                <Stepper
                    label="Resume after"
                    value={settings.mediaResumeSeconds >= RESUME_NEVER ? "Never" : `${settings.mediaResumeSeconds} s`}
                    disabled={!settings.pauseMedia}
                    onDown={
                        settings.mediaResumeSeconds > 1
                            ? () => setSayAgain({mediaResumeSeconds: settings.mediaResumeSeconds - 1})
                            : undefined
                    }
                    onUp={
                        settings.mediaResumeSeconds < RESUME_NEVER
                            ? () => setSayAgain({mediaResumeSeconds: settings.mediaResumeSeconds + 1})
                            : undefined
                    } />
            </Column>
            <Column heading="Discord" last>
                <Checkbox
                    label="Lower Discord's volume during transmissions"
                    checked={settings.duckDiscord}
                    onChange={value => setSayAgain({duckDiscord: value})} />
                <Stepper
                    label="Reduce volume by"
                    value={`${settings.duckPercent}%`}
                    disabled={!settings.duckDiscord}
                    onDown={
                        settings.duckPercent > 10
                            ? () => setSayAgain({duckPercent: settings.duckPercent - 10})
                            : undefined
                    }
                    onUp={
                        settings.duckPercent < 100
                            ? () => setSayAgain({duckPercent: settings.duckPercent + 10})
                            : undefined
                    }/>
            </Column>
        </div>
    );
}

export default EffectsSettings;
