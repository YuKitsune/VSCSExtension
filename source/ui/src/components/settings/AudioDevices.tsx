import {useEffect, useState} from "react";
import {useVscsStore} from "../../lib/store.ts";
import {transport} from "../../lib/transport.ts";
import type {AudioDeviceInfo, AudioDevices as Devices} from "../../lib/types.ts";
import SectionHeading from "./SectionHeading.tsx";

// The audio devices vatSys uses for the frequencies and the coordination lines, as in its audio settings window: the
// headset, the microphone, and a speaker (one of its additional devices, which plays the VSCS's sounds too), and
// realistic HF. They follow changes from any UI, and from vatSys (a device plugged in, or chosen there). As there,
// adding or removing the speaker and changing realistic HF wait until disconnected from the voice server.
function AudioDevices() {
    // In the store, which every UI's changes (and vatSys's) update
    const devices = useVscsStore(state => state.audioDevices);
    const setDevices = (audioDevices: Devices) => useVscsStore.setState({audioDevices});
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | undefined>();

    const linked = useVscsStore(state => state.linked);
    useEffect(() => {
        if (!linked) return;
        setError(undefined);
        transport
            .invoke<Devices>("audio_get_devices")
            .then(setDevices)
            .catch((e: unknown) => setError(message(e)));
    }, [linked]);

    const change = async (command: () => Promise<Devices>) => {
        setBusy(true);
        setError(undefined);
        try {
            setDevices(await command());
        } catch (e) {
            setError(message(e));
            // Show what vatSys now uses, which may not be what was chosen
            transport
                .invoke<Devices>("audio_get_devices")
                .then(setDevices)
                .catch(() => {});
        } finally {
            setBusy(false);
        }
    };

    const choose = (kind: "input" | "output" | "speaker", id: string) =>
        void change(() => transport.invoke<Devices>("audio_set_device", {kind, id}));

    const locked = devices?.locked === true;
    const speaker = devices?.speaker ?? null;

    return (
        <div className="h-full grow min-w-0 flex flex-col">
            <SectionHeading>Devices</SectionHeading>
            <div className="px-3 py-1.5 flex flex-col gap-3 overflow-auto">
                <DeviceSelector
                    name="Headset"
                    devices={devices?.outputs}
                    selected={devices?.output}
                    disabled={busy}
                    onChange={id => choose("output", id)}
                />
                <DeviceSelector
                    name="Microphone"
                    devices={devices?.inputs}
                    selected={devices?.input}
                    disabled={busy}
                    onChange={id => choose("input", id)}
                />
                <DeviceSelector
                    name="Speaker"
                    devices={devices?.outputs}
                    selected={speaker}
                    none={{disabled: locked && speaker !== null}}
                    disabled={busy || (locked && speaker === null)}
                    onChange={id => choose("speaker", id)}
                />
                <label className="flex flex-row items-center gap-2 font-semibold">
                    <input
                        type="checkbox"
                        className="w-6 h-6 accent-blue-700"
                        checked={devices?.realisticHf === true}
                        disabled={devices === undefined || busy || locked}
                        onChange={e => {
                            const value = e.target.checked;
                            void change(() => transport.invoke<Devices>("audio_set_realistic_hf", {value}));
                        }}
                    />
                    Realistic HF
                </label>
                {locked && (
                    <p className="text-sm">
                        Disconnect from the voice server to add or remove the speaker, or change realistic HF.
                    </p>
                )}
                {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}
            </div>
        </div>
    );
}

// As the vacs client's (components/settings/DeviceSelector.tsx): the device's role, and a list to choose it from
function DeviceSelector(props: {
    name: string;
    devices: AudioDeviceInfo[] | undefined;
    selected: string | null | undefined;
    disabled: boolean;
    /** Offers (None) first, for a device that is optional; disabled if it cannot be chosen now. */
    none?: {disabled: boolean};
    onChange: (id: string) => void;
}) {
    const {name, devices, selected, none, disabled, onChange} = props;
    const known = devices?.some(d => d.id === selected) === true;

    return (
        <label className="flex flex-col gap-1">
            <span className="w-full text-center font-semibold">{name}</span>
            <select
                className="h-12 w-full px-2 bg-gray-300 border-2 border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700 rounded text-base disabled:text-gray-500"
                value={known ? (selected ?? "") : ""}
                disabled={disabled || devices === undefined || (devices.length === 0 && none === undefined)}
                onChange={e => onChange(e.target.value)}
            >
                {devices === undefined ? (
                    <option value="">Loading…</option>
                ) : none !== undefined ? (
                    <option value="" disabled={none.disabled}>
                        (None)
                    </option>
                ) : devices.length === 0 ? (
                    <option value="">No devices</option>
                ) : (
                    !known && (
                        <option value="" disabled>
                            None
                        </option>
                    )
                )}
                {devices?.map(device => (
                    <option key={device.id} value={device.id}>
                        {device.name}
                    </option>
                ))}
            </select>
        </label>
    );
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default AudioDevices;
