import {useVscsStore} from "../../lib/store.ts";
import {REPEAT_OFF} from "../../lib/types.ts";
import {Checkbox, Column, Dropdown, Stepper, setSayAgain} from "./SayAgainControls.tsx";

type Tone = "off" | "during" | "after";

const TONES: {value: Tone; label: string}[] = [
    {value: "off", label: "Off"},
    {value: "during", label: "During overtransmission"},
    {value: "after", label: "After transmission completes"},
];

// The Alerts tab: a station calling over your transmission (Blocked, which Say Again always catches), and handoffs.
// The tones play at vatSys's alert volume.
function AlertSettings() {
    const settings = useVscsStore(state => state.sayAgainSettings);

    if (settings === undefined) return null;

    const tone: Tone = !settings.overYouTone ? "off" : settings.overYouToneDuring ? "during" : "after";

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Blocked">
                <Checkbox
                    label="Display overtransmission alert"
                    checked={settings.overYouUi}
                    onChange={value => setSayAgain({overYouUi: value})}
                >
                    BLOCKED on the SAY AGAIN key, and the frequency flashing red.
                </Checkbox>
                <Dropdown
                    label="Tone"
                    value={tone}
                    options={TONES}
                    onChange={value =>
                        setSayAgain({overYouTone: value !== "off", overYouToneDuring: value === "during"})
                    }
                />
            </Column>
            <Column heading="Handoff" last>
                <Checkbox
                    label="Handoff alert"
                    checked={settings.handoffAlert}
                    onChange={value => setSayAgain({handoffAlert: value})}
                />
                <Stepper
                    label="Repeat"
                    value={settings.handoffRepeatSeconds <= REPEAT_OFF ? "Off" : `${settings.handoffRepeatSeconds} s`}
                    disabled={!settings.handoffAlert}
                    onDown={
                        settings.handoffRepeatSeconds > REPEAT_OFF
                            ? () => setSayAgain({handoffRepeatSeconds: settings.handoffRepeatSeconds - 1})
                            : undefined
                    }
                    onUp={
                        settings.handoffRepeatSeconds < 10
                            ? () => setSayAgain({handoffRepeatSeconds: settings.handoffRepeatSeconds + 1})
                            : undefined
                    }
                >
                    How often the tone repeats while a handoff to you waits.
                </Stepper>
            </Column>
        </div>
    );
}

export default AlertSettings;
