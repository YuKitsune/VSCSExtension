import {clsx} from "clsx";
import type {CSSProperties, MouseEvent, PointerEvent, ReactNode} from "react";

// From the vacs client (components/ui/Button.tsx), with its classes written for Tailwind 3.

export type ButtonColor =
    | "gray"
    | "cyan"
    | "green"
    | "blue"
    | "cornflower"
    | "emerald"
    | "red"
    | "salmon"
    | "peach"
    | "honey"
    | "sage"
    | "yellow"
    /** A selected button: vatSys's VSCSButtonSelected (VSCS_COLOURS.selected). */
    | "selected";
export type ButtonHighlightColor = "green" | "gray";

export type ButtonProps = {
    color: ButtonColor;
    className?: string;
    children?: ReactNode;
    onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
    /** For a key that is held down, such as push to talk. */
    onPointerDown?: (event: PointerEvent<HTMLButtonElement>) => void;
    onPointerUp?: (event: PointerEvent<HTMLButtonElement>) => void;
    onPointerCancel?: (event: PointerEvent<HTMLButtonElement>) => void;
    onLostPointerCapture?: (event: PointerEvent<HTMLButtonElement>) => void;
    disabled?: boolean;
    softDisabled?: boolean;
    highlight?: ButtonHighlightColor;
    style?: CSSProperties;
    /**
     * Any colour (#rrggbb) in place of color, such as a vatSys profile's. The bevel and the text colour are made from
     * it, so the button looks like the others.
     */
    customColor?: string;
    /**
     * Any colour (#rrggbb) for the key's inside, framed by its own colour (color or customColor), as highlight does
     * with its colours.
     */
    customHighlight?: string;
};

/** The CSS variables that the btn-custom class (styles.css) paints a custom colour with. */
function customColorStyle(hex: string): CSSProperties {
    const rgb = parseHex(hex);
    const mix = (target: number, amount: number) =>
        `rgb(${rgb.map(c => Math.round(c + (target - c) * amount)).join(",")})`;

    // Relative luminance, roughly: dark colours (vatSys's purple open coldline) get white text
    const luminance = (0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2]) / 255;

    return {
        "--btn-bg": hex,
        "--btn-light": mix(255, 0.6),
        "--btn-dark": mix(0, 0.6),
        color: luminance < 0.45 ? "white" : "black",
    } as CSSProperties;
}

function parseHex(hex: string): [number, number, number] {
    const value = parseInt(hex.replace("#", ""), 16);
    return Number.isNaN(value) ? [128, 128, 128] : [(value >> 16) & 255, (value >> 8) & 255, value & 255];
}

const ButtonColors: Record<ButtonColor, string> = {
    cyan: "bg-[#92e1fe] bevel-light-cyan-100 bevel-dark-cyan-950",
    green: "bg-[#4b8747] bevel-light-green-200 bevel-dark-green-950",
    gray: "bg-gray-300 bevel-light-gray-100 bevel-dark-gray-700 bevel-3",
    blue: "bg-blue-700 bevel-light-blue-300 bevel-dark-blue-900 text-white",
    cornflower: "bg-[#5B95F9] bevel-light-blue-300 bevel-dark-blue-900",
    emerald: "bg-[#05cf9c] bevel-light-green-200 bevel-dark-green-950",
    red: "bg-red-500 bevel-light-red-200 bevel-dark-red-900",
    salmon: "bg-red-400 bevel-light-red-200 bevel-dark-red-900",
    peach: "bg-[#ffdf9e] bevel-light-orange-100 bevel-dark-yellow-600",
    honey: "bg-[#ffc246] bevel-light-orange-100 bevel-dark-yellow-700",
    sage: "bg-[#9bc997] bevel-light-[#b1d5ae] bevel-dark-[#2c3b2b]",
    yellow: "bg-[#f8ec2c] bevel-light-yellow-100 bevel-dark-[#aea51f]",
    selected: "bg-[#1F6FEB] text-white bevel-light-[#8db5f5] bevel-dark-[#0f3a80]",
};

const ActiveButtonColors: Record<ButtonColor, string> = {
    cyan: "active:bevel-light-cyan-950 active:bevel-dark-cyan-100",
    green: "active:bevel-light-green-950 active:bevel-dark-green-200",
    gray: "active:bevel-light-gray-700 active:bevel-dark-gray-100",
    blue: "active:bevel-light-blue-900 active:bevel-dark-blue-300",
    cornflower:
        "active:bevel-light-blue-900 active:bevel-dark-blue-300",
    emerald:
        "active:bevel-light-green-950 active:bevel-dark-green-200",
    red: "active:bevel-light-red-900 active:bevel-dark-red-200",
    salmon: "active:bevel-light-red-900 active:bevel-dark-red-200",
    peach: "active:bevel-light-yellow-600 active:bevel-dark-orange-100",
    honey: "active:bevel-light-yellow-700 active:bevel-dark-orange-100",
    sage: "active:bevel-light-[#2c3b2b] active:bevel-dark-[#b1d5ae]",
    yellow: "active:bevel-light-[#aea51f] active:bevel-dark-yellow-100",
    selected: "active:bevel-light-[#0f3a80] active:bevel-dark-[#8db5f5]",
};

const ButtonHighlightColors: Record<ButtonHighlightColor, string> = {
    green: "bg-[#4b8747]",
    gray: "bg-gray-300",
};

// A disabled key (or one that only shows something, softDisabled) keeps its size and bevel, as vatSys's VSCS shows its
// keys: it does not press in. Its caller greys its text.
function Button(props: ButtonProps) {
    const isPressable = !props.disabled && !props.softDisabled;
    const isTextChild = typeof props.children === "string" || typeof props.children === "number";
    const content = isTextChild ? <p className="w-full text-center">{props.children}</p> : props.children;

    return (
        <button
            type="button"
            className={clsx(
                // Every key has a 1px black outline, inside its edge so it keeps its size
                "leading-5 w-20 bevel rounded-md font-semibold cursor-pointer disabled:cursor-not-allowed outline outline-1 outline-black -outline-offset-1",
                props.customColor !== undefined
                    ? ["btn-custom", isPressable && "btn-custom-pressable"]
                    : [ButtonColors[props.color], isPressable && ActiveButtonColors[props.color]],
                props.className,
                (props.highlight !== undefined || props.customHighlight !== undefined) && "p-1.5",
                isPressable && "active:*:translate-y-px active:*:translate-x-px",
            )}
            style={props.customColor !== undefined ? {...customColorStyle(props.customColor), ...props.style} : props.style}
            onClick={props.onClick}
            onPointerDown={props.onPointerDown}
            onPointerUp={props.onPointerUp}
            onPointerCancel={props.onPointerCancel}
            onLostPointerCapture={props.onLostPointerCapture}
            disabled={props.disabled}
        >
            {props.customHighlight !== undefined ? (
                <div
                    className="w-full h-full text-center flex flex-col items-center justify-center"
                    style={{
                        background: props.customHighlight,
                        color: customColorStyle(props.customHighlight).color,
                    }}
                >
                    {content}
                </div>
            ) : props.highlight === undefined ? (
                content
            ) : (
                <div
                    className={clsx(
                        "w-full h-full text-center flex flex-col items-center justify-center",
                        ButtonHighlightColors[props.highlight],
                    )}
                >
                    {content}
                </div>
            )}
        </button>
    );
}

export default Button;
