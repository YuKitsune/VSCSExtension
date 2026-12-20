import {clsx} from "clsx";
import type {ReactNode} from "react";
import {changeSayAgainSettings} from "../../lib/store.ts";
import type {SayAgainSettings} from "../../lib/types.ts";
import Button from "../Button.tsx";
import SectionHeading from "./SectionHeading.tsx";

// The controls of the Play Back, Alerts and Effects tabs, which hold Say Again's settings. Each says what it does in
// muted text under it, not in a tooltip, as a tablet has none. The extension keeps each value in its range and saves it.

/** Changes some of Say Again's settings. */
export const setSayAgain = (change: Partial<SayAgainSettings>) => void changeSayAgainSettings(change);

// A section of a tab, headed as the settings menu's are
export function Column({heading, last = false, children}: {heading: string; last?: boolean; children: ReactNode}) {
    return (
        <div className={clsx("h-full flex-1 min-w-0 flex flex-col", !last && "border-r-2 border-zinc-200")}>
            <SectionHeading>{heading}</SectionHeading>
            <div className="px-3 py-3 flex flex-col gap-3">{children}</div>
        </div>
    );
}

/** What a setting does, in muted text. */
export function Help({children}: {children: ReactNode}) {
    return <p className="text-sm text-slate-600">{children}</p>;
}

// A setting that is on or off, as the Audio tab's Realistic HF, with its help under it
export function Checkbox(props: {
    label: string;
    checked: boolean;
    disabled?: boolean;
    onChange: (value: boolean) => void;
    children?: ReactNode;
}) {
    return (
        <div className="flex flex-col gap-0.5">
            <label
                className={clsx("flex flex-row items-center gap-2 font-semibold", props.disabled && "text-gray-500")}
            >
                <input
                    type="checkbox"
                    className="w-6 h-6 shrink-0 accent-blue-700"
                    checked={props.checked}
                    disabled={props.disabled}
                    onChange={e => props.onChange(e.target.checked)}
                />
                {props.label}
            </label>
            {props.children !== undefined && (
                <div className="pl-8">
                    <Help>{props.children}</Help>
                </div>
            )}
        </div>
    );
}

// A choice from a list, as the Audio tab's devices, with its help under it
export function Dropdown<T extends string>(props: {
    label: string;
    value: T;
    options: {value: T; label: string}[];
    disabled?: boolean;
    onChange: (value: T) => void;
    children?: ReactNode;
}) {
    return (
        <div className="flex flex-col gap-1">
            <label
                className={clsx("flex flex-row items-center gap-2 font-semibold", props.disabled && "text-gray-500")}
            >
                <span className="w-24 shrink-0">{props.label}</span>
                <select
                    className="h-12 grow min-w-0 px-2 bg-gray-300 border-2 border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700 rounded text-base font-normal disabled:text-gray-500"
                    value={props.value}
                    disabled={props.disabled}
                    onChange={e => props.onChange(e.target.value as T)}
                >
                    {props.options.map(option => (
                        <option key={option.value} value={option.value}>
                            {option.label}
                        </option>
                    ))}
                </select>
            </label>
            {props.children !== undefined && <Help>{props.children}</Help>}
        </div>
    );
}

// A value with − and + keys, like the zoom's. A key without its handler is at the end of the range.
export function Stepper(props: {
    label: string;
    value: string;
    disabled?: boolean;
    onDown?: () => void;
    onUp?: () => void;
    children?: ReactNode;
}) {
    return (
        <div className="flex flex-col gap-1">
            <div
                className={clsx(
                    "h-12 flex flex-row items-center gap-2 [&>button]:h-full",
                    props.disabled && "text-gray-500",
                )}
            >
                <p className="w-24 shrink-0 font-semibold leading-4">{props.label}</p>
                <Button
                    color="gray"
                    className="w-12 text-xl"
                    disabled={props.disabled || props.onDown === undefined}
                    onClick={props.onDown}
                >
                    −
                </Button>
                <p className="w-16 text-center font-semibold whitespace-nowrap">{props.value}</p>
                <Button
                    color="gray"
                    className="w-12 text-xl"
                    disabled={props.disabled || props.onUp === undefined}
                    onClick={props.onUp}
                >
                    +
                </Button>
            </div>
            {props.children !== undefined && <Help>{props.children}</Help>}
        </div>
    );
}
