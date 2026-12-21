import {changeAlertSettings, useVscsStore} from "../../lib/store.ts";
import {type AlertSettings as Alerts, type BlockedTone, REPEAT_OFF} from "../../lib/types.ts";
import {Checkbox, Column, Dropdown, Stepper} from "./SettingsControls.tsx";

const setAlerts = (change: Partial<Alerts>) => void changeAlertSettings(change);

const TONES: {value: BlockedTone; label: string}[] = [
    {value: "off", label: "Off"},
    {value: "during", label: "During overtransmission"},
    {value: "after", label: "After transmission completes"},
];

// The Alerts tab: a station calling over your transmission (Blocked, which is always caught), and handoffs.
// The tones play at vatSys's alert volume.
function AlertSettings() {
    const settings = useVscsStore(state => state.alertSettings);

    if (settings === undefined) return null;

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Blocked">
                <Checkbox
                    label="Display overtransmission alert"
                    checked={settings.showBlocked}
                    onChange={value => setAlerts({showBlocked: value})}
                >
                    BLOCKED on the SAY AGAIN key, and the frequency flashing red.
                </Checkbox>
                <Dropdown
                    label="Tone"
                    value={settings.blockedTone}
                    options={TONES}
                    onChange={value => setAlerts({blockedTone: value})}
                />
            </Column>
            <Column heading="Handoff" last>
                <Checkbox
                    label="Handoff alert"
                    checked={settings.handoffAlert}
                    onChange={value => setAlerts({handoffAlert: value})}
                />
                <Stepper
                    label="Repeat"
                    value={settings.handoffRepeatSeconds <= REPEAT_OFF ? "Off" : `${settings.handoffRepeatSeconds} s`}
                    disabled={!settings.handoffAlert}
                    onDown={
                        settings.handoffRepeatSeconds > REPEAT_OFF
                            ? () => setAlerts({handoffRepeatSeconds: settings.handoffRepeatSeconds - 1})
                            : undefined
                    }
                    onUp={
                        settings.handoffRepeatSeconds < 10
                            ? () => setAlerts({handoffRepeatSeconds: settings.handoffRepeatSeconds + 1})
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
