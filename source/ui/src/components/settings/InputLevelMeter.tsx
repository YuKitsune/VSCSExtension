import {clsx} from "clsx";
import {useEffect, useRef, useState} from "react";
import {onInputLevel} from "../../lib/input-level.ts";
import {useVscsStore} from "../../lib/store.ts";
import {transport} from "../../lib/transport.ts";

// vatSys's meter colours: blue, green from 70%, red from 90%
const GREEN = 0.7;
const RED = 0.9;
const PEAK_HOLD_MS = 1000;
// As a VU meter: the bar rises at once, and falls at most this much of the scale a second, so it reads steadily
const FALL_PER_SECOND = 1.5;

// The microphone's level, as the vacs client's meter (components/settings/InputLevelMeter.tsx) beside its microphone
// slider, with vatSys's ranges and peak hold (its audio settings window's InputLevelMeter). The extension sends the level
// only while a meter shows it. The frame turns red while a peak in the red is held: the microphone is too loud.
function InputLevelMeter() {
    const [level, setLevel] = useState(0);
    const target = useRef(0);
    const [peak, setPeak] = useState(0);
    const peakAt = useRef(0);
    const [error, setError] = useState<string | undefined>();

    const linked = useVscsStore(state => state.linked);
    useEffect(() => {
        if (!linked) return;
        const stop = onInputLevel(value => {
            const now = Date.now();
            target.current = value;
            setPeak(current => {
                if (value >= current || now - peakAt.current > PEAK_HOLD_MS) {
                    peakAt.current = now;
                    return value;
                }
                return current;
            });
        });
        setError(undefined);
        transport
            .invoke("audio_meter_start")
            .catch((e: unknown) => setError(e instanceof Error ? e.message : String(e)));
        return () => {
            stop();
            transport.invoke("audio_meter_stop").catch(() => {});
            target.current = 0;
            setLevel(0);
            setPeak(0);
        };
    }, [linked]);

    // Each frame, the bar goes up to the latest level, or falls towards it
    useEffect(() => {
        let frame = 0;
        let last = performance.now();
        const step = (now: number) => {
            const fall = (FALL_PER_SECOND * (now - last)) / 1000;
            last = now;
            setLevel(current => {
                const next = Math.max(target.current, current - fall);
                return Math.abs(next - current) < 0.001 ? current : next;
            });
            frame = requestAnimationFrame(step);
        };
        frame = requestAnimationFrame(step);
        return () => cancelAnimationFrame(frame);
    }, []);

    // Let a held peak drop once it is old, even with no new level
    useEffect(() => {
        if (peak <= level) return;
        const timer = setTimeout(() => setPeak(level), Math.max(0, PEAK_HOLD_MS - (Date.now() - peakAt.current)));
        return () => clearTimeout(timer);
    }, [peak, level]);

    return (
        <div
            role="meter"
            aria-label="Microphone level"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(level * 100)}
            title={error ?? "Microphone level"}
            className={clsx(
                "relative w-4 h-full border-2 rounded overflow-hidden flex flex-col",
                peak >= RED ? "border-red-700" : "border-gray-600",
                error !== undefined && "opacity-40",
            )}
        >
            <div className="bg-red-500 w-full" style={{height: `${(1 - RED) * 100}%`}} />
            <div className="bg-green-500 w-full" style={{height: `${(RED - GREEN) * 100}%`}} />
            <div className="bg-blue-600 w-full grow" />
            {/* Darkens the meter above the level */}
            <div className="absolute top-0 inset-x-0 bg-black/60" style={{height: `${(1 - level) * 100}%`}} />
            {peak > 0 && (
                <div
                    className={clsx("absolute inset-x-0 h-0.5", peak >= RED ? "bg-red-300" : "bg-white")}
                    style={{bottom: `calc(${peak * 100}% - 1px)`}}
                />
            )}
        </div>
    );
}

export default InputLevelMeter;
