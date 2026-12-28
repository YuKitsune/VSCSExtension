import {changeCoordinationSettings, useVscsStore} from "../../lib/store.ts";
import {Checkbox, Column, Help} from "./SettingsControls.tsx";

// The Calls tab: how line calls are taken
function CallSettings() {
    const settings = useVscsStore(state => state.coordinationSettings);

    if (settings === undefined) return null;

    return (
        <div className="h-full w-full flex flex-row">
            <Column heading="Calls" last>
                <Checkbox
                    label="Allow simultaneous calls"
                    checked={settings.canHaveSimultaneousCalls}
                    onChange={value => void changeCoordinationSettings({canHaveSimultaneousCalls: value})}
                >
                    <Help>
                        A hotline that comes in during a call opens beside it, and answering a call keeps the others. The
                        calls on show under the call queue. Off: one call at a time, and a hotline that comes in during a
                        call is rejected.
                    </Help>
                </Checkbox>
                <Checkbox
                    label="Include sector lines"
                    checked={settings.shouldIncludeSectorLines}
                    onChange={value => void changeCoordinationSettings({shouldIncludeSectorLines: value})}
                >
                    <Help>
                        A line to each sector another controller has while its own position is offline, marked with a
                        ghost. Calling it calls that controller. Their calls still ring on their own line.
                    </Help>
                </Checkbox>
            </Column>
        </div>
    );
}

export default CallSettings;
