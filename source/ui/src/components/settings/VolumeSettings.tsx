import {type ReactNode, useEffect, useRef, useState} from "react";
import bellRing from "../../assets/bell-ring.svg";
import headphones from "../../assets/headphones.svg";
import mic from "../../assets/mic.svg";
import phone from "../../assets/phone.svg";
import triangleAlert from "../../assets/triangle-alert.svg";
import {useVscsStore} from "../../lib/store.ts";
import {transport} from "../../lib/transport.ts";
import type {AudioVolumes, VolumeKind} from "../../lib/types.ts";
import InputLevelMeter from "./InputLevelMeter.tsx";
import SectionHeading from "./SectionHeading.tsx";
import VolumeSlider from "./VolumeSlider.tsx";

// The volumes, as the vacs client's (components/settings/VolumeSettings.tsx): groups of sliders, each with an icon and a
// name. They are vatSys's own volumes, the same as in its audio settings window. They follow changes from any UI (the
// store has the latest), except a slider held here, which shows where it is held until it is let go.
function VolumeSettings({onError}: {onError: (error: string | undefined) => void}) {
    const stored = useVscsStore(state => state.volumes);
    const [held, setHeld] = useState<{kind: VolumeKind; position: number} | undefined>();
    const send = useVolumeSender(() => setHeld(undefined), onError);
    const volumes = stored && held ? {...stored, [held.kind]: held.position} : stored;

    const linked = useVscsStore(state => state.linked);
    useEffect(() => {
        if (!linked) return;
        transport
            .invoke<AudioVolumes>("audio_get_volumes")
            .then(value => {
                useVscsStore.setState({volumes: value});
                onError(undefined);
            })
            .catch((e: unknown) => onError(message(e)));
    }, [linked, onError]);

    const slider = (kind: VolumeKind, icon: string, name: ReactNode, label: string) => (
        <div className="w-24 h-full flex flex-col items-center">
            <img src={icon} className="pt-1 h-10 w-10 object-contain" alt="" draggable={false} />
            <p className="h-10 font-semibold text-center leading-5 flex items-center">{name}</p>
            <VolumeSlider
                label={label}
                position={volumes?.[kind] ?? 0}
                disabled={volumes === undefined}
                onChange={position => {
                    setHeld({kind, position});
                    send(kind, position, false);
                }}
                onRelease={position => send(kind, position, true)}
            />
        </div>
    );

    return (
        <>
            <Group title="Radio">
                {slider("radio", headphones, "Headset", "Radio volume")}
                {slider("microphone", mic, "Micro\u00adphone", "Microphone volume")}
                {/* Level with the slider's track: under the icon and name, and its margin */}
                <div className="h-full shrink-0 pt-[5.5rem] pb-2 pr-2">
                    <InputLevelMeter />
                </div>
            </Group>
            <Group title="Coordination">{slider("coordination", phone, "Calls", "Coordination volume")}</Group>
            <Group title="Sounds">
                {slider("tones", bellRing, "Tones", "VSCS tones volume")}
                {slider("alerts", triangleAlert, "Alerts", "Alerts volume")}
            </Group>
        </>
    );
}

function Group({title, children}: {title: string; children: ReactNode}) {
    return (
        <div className="h-full border-r-2 border-zinc-200 flex flex-col">
            <SectionHeading>{title}</SectionHeading>
            <div className="w-full grow min-h-0 px-1 pt-1.5 pb-2 flex flex-row">{children}</div>
        </div>
    );
}

/**
 * Sends volumes to vatSys while a slider moves: one at a time, each the latest position, so the volume follows the
 * slider without a queue of stale ones. The last, on letting go, is always sent; once it is done, onReleased.
 */
function useVolumeSender(onReleased: () => void, onError: (error: string | undefined) => void) {
    const busy = useRef(false);
    const next = useRef<{kind: VolumeKind; position: number; final: boolean} | undefined>(undefined);

    const pump = async () => {
        if (busy.current) return;
        busy.current = true;
        try {
            while (next.current !== undefined) {
                const {kind, position, final} = next.current;
                next.current = undefined;
                try {
                    const volumes = await transport.invoke<AudioVolumes>("audio_set_volume", {kind, value: position});
                    useVscsStore.setState({volumes});
                    onError(undefined);
                } catch (e) {
                    onError(message(e));
                }
                if (final && next.current === undefined) onReleased();
            }
        } finally {
            busy.current = false;
        }
    };

    return (kind: VolumeKind, position: number, final: boolean) => {
        next.current = {kind, position, final};
        void pump();
    };
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default VolumeSettings;
