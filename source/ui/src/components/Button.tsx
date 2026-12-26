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
    cyan: "bg-[#92e1fe] border-t-cyan-100 border-l-cyan-100 border-r-cyan-950 border-b-cyan-950",
    green: "bg-[#4b8747] border-t-green-200 border-l-green-200 border-r-green-950 border-b-green-950",
    gray: "bg-gray-300 border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700 border-[3px] outline outline-1 outline-gray-700 [outline-offset:-1px]",
    blue: "bg-blue-700 border-t-blue-300 border-l-blue-300 border-r-blue-900 border-b-blue-900 text-white",
    cornflower: "bg-[#5B95F9] border-t-blue-300 border-l-blue-300 border-r-blue-900 border-b-blue-900",
    emerald: "bg-[#05cf9c] border-t-green-200 border-l-green-200 border-r-green-950 border-b-green-950",
    red: "bg-red-500 border-t-red-200 border-l-red-200 border-r-red-900 border-b-red-900",
    salmon: "bg-red-400 border-t-red-200 border-l-red-200 border-r-red-900 border-b-red-900",
    peach: "bg-[#ffdf9e] border-t-orange-100 border-l-orange-100 border-r-yellow-600 border-b-yellow-600",
    honey: "bg-[#ffc246] border-t-orange-100 border-l-orange-100 border-r-yellow-700 border-b-yellow-700",
    sage: "bg-[#9bc997] border-t-[#b1d5ae] border-l-[#b1d5ae] border-r-[#2c3b2b] border-b-[#2c3b2b]",
    yellow: "bg-[#f8ec2c] border-t-yellow-100 border-l-yellow-100 border-r-[#aea51f] border-b-[#aea51f]",
    selected: "bg-[#1F6FEB] text-white border-t-[#8db5f5] border-l-[#8db5f5] border-r-[#0f3a80] border-b-[#0f3a80]",
};

const ActiveButtonColors: Record<ButtonColor, string> = {
    cyan: "active:border-r-cyan-100 active:border-b-cyan-100 active:border-t-cyan-950 active:border-l-cyan-950",
    green: "active:border-r-green-200 active:border-b-green-200 active:border-t-green-950 active:border-l-green-950",
    gray: "active:border-r-gray-100 active:border-b-gray-100 active:border-t-gray-700 active:border-l-gray-700",
    blue: "active:border-r-blue-300 active:border-b-blue-300 active:border-t-blue-900 active:border-l-blue-900",
    cornflower:
        "active:border-r-blue-300 active:border-b-blue-300 active:border-t-blue-900 active:border-l-blue-900",
    emerald:
        "active:border-r-green-200 active:border-b-green-200 active:border-t-green-950 active:border-l-green-950",
    red: "active:border-r-red-200 active:border-b-red-200 active:border-t-red-900 active:border-l-red-900",
    salmon: "active:border-r-red-200 active:border-b-red-200 active:border-t-red-900 active:border-l-red-900",
    peach: "active:border-r-orange-100 active:border-b-orange-100 active:border-t-yellow-600 active:border-l-yellow-600",
    honey: "active:border-r-orange-100 active:border-b-orange-100 active:border-t-yellow-700 active:border-l-yellow-700",
    sage: "active:border-r-[#b1d5ae] active:border-b-[#b1d5ae] active:border-t-[#2c3b2b] active:border-l-[#2c3b2b]",
    yellow: "active:border-r-yellow-100 active:border-b-yellow-100 active:border-t-[#aea51f] active:border-l-[#aea51f]",
    selected: "active:border-r-[#8db5f5] active:border-b-[#8db5f5] active:border-t-[#0f3a80] active:border-l-[#0f3a80]",
};

const ForceDisabledButtonColors: Record<ButtonColor, string> = {
    cyan: "!border-cyan-900 !border",
    green: "!border-green-950 !border",
    gray: "!border-gray-300 !border-2 !outline-gray-700",
    blue: "!border-blue-950 !border",
    cornflower: "!border-blue-950 !border",
    emerald: "!border-emerald-950 !border",
    red: "!border-red-950 !border",
    salmon: "!border-red-950 !border",
    peach: "!border-yellow-600 !border",
    honey: "!border-yellow-700 !border",
    sage: "!border-gray-700 !border",
    yellow: "!border-[#958e1a] !border",
    selected: "!border-[#0f3a80] !border",
};

const ButtonHighlightColors: Record<ButtonHighlightColor, string> = {
    green: "bg-[#4b8747]",
    gray: "bg-gray-300",
};

function Button(props: ButtonProps) {
    const isTextChild = typeof props.children === "string" || typeof props.children === "number";
    const content = isTextChild ? <p className="w-full text-center">{props.children}</p> : props.children;

    return (
        <button
            type="button"
            className={clsx(
                "leading-5 w-20 border-2 rounded-md font-semibold cursor-pointer disabled:cursor-not-allowed",
                props.customColor !== undefined
                    ? ["btn-custom", (props.disabled || props.softDisabled) && "btn-custom-disabled"]
                    : [
                          ButtonColors[props.color],
                          ActiveButtonColors[props.color],
                          (props.disabled || props.softDisabled) && ForceDisabledButtonColors[props.color],
                      ],
                props.className,
                (props.highlight !== undefined || props.customHighlight !== undefined) && "p-1.5",
                !props.disabled && !props.softDisabled && "active:*:translate-y-px active:*:translate-x-px",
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
