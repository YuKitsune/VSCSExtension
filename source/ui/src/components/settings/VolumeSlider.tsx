import {clsx} from "clsx";
import {type PointerEvent, useRef, useState} from "react";

// The vacs client's volume slider (components/settings/VolumeSlider.tsx): a blue bar in a sunken track, with a raised
// knob. It follows the pointer (mouse, pen or finger) while held, and the volume follows it as it moves.

type VolumeSliderProps = {
    /** From 0 (the bottom) to 1 (the top). */
    position: number;
    onChange: (position: number) => void;
    /** When it is let go, with where it was let go. */
    onRelease: (position: number) => void;
    disabled?: boolean;
    label: string;
};

// 2.25rem at the top and bottom, which the knob may go into
const PADDING = 36;

function VolumeSlider({position, onChange, onRelease, disabled, label}: VolumeSliderProps) {
    const [dragging, setDragging] = useState(false);
    const last = useRef(position);

    const positionAt = (event: PointerEvent<HTMLDivElement>) => {
        const rect = event.currentTarget.getBoundingClientRect();
        const usable = rect.height - PADDING * 2;
        const y = Math.max(0, Math.min(event.clientY - rect.top - PADDING, usable));
        return 1 - y / usable;
    };

    const move = (event: PointerEvent<HTMLDivElement>) => {
        last.current = positionAt(event);
        onChange(last.current);
    };

    return (
        <div
            role="slider"
            aria-label={label}
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(position * 100)}
            className={clsx(
                "relative h-full w-[4.75rem] my-2 mx-3 border-2 border-gray-500 rounded-lg px-4 py-9 touch-none",
                disabled && "opacity-50",
            )}
            onPointerDown={event => {
                if (disabled || event.button !== 0) return;
                event.currentTarget.setPointerCapture(event.pointerId);
                setDragging(true);
                move(event);
            }}
            onPointerMove={event => {
                if (dragging) move(event);
            }}
            onPointerUp={() => {
                if (!dragging) return;
                setDragging(false);
                onRelease(last.current);
            }}
            onLostPointerCapture={() => {
                if (!dragging) return;
                setDragging(false);
                onRelease(last.current);
            }}
        >
            <div className="h-full w-full border-2 border-b-gray-100 border-r-gray-100 border-l-gray-700 border-t-gray-700 flex flex-col-reverse">
                <div className="w-full bg-blue-600" style={{height: `${position * 100}%`}} />
            </div>
            <div
                className={clsx(
                    "dotted-background absolute -translate-y-1/2 left-0 w-full aspect-square shadow-[0_0_0_1px_#364153] rounded-md bg-blue-600 border-2",
                    disabled ? "cursor-default" : "cursor-pointer",
                    dragging
                        ? "border-b-blue-200 border-r-blue-200 border-l-blue-900 border-t-blue-900 shadow-none"
                        : "border-t-blue-200 border-l-blue-200 border-r-blue-900 border-b-blue-900",
                )}
                style={{top: `calc(${PADDING}px + (1 - ${position}) * (100% - ${PADDING * 2}px))`}}
            />
        </div>
    );
}

export default VolumeSlider;
