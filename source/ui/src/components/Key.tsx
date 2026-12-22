import {clsx} from "clsx";
import type {KeyBinding} from "../lib/keys.ts";
import Button from "./Button.tsx";
import ButtonLabel from "./ButtonLabel.tsx";

/**
 * A key: looks and acts as what it is bound to has it ({@link KeyBinding}). It knows nothing of lines, ATISes or
 * anything else a key can be bound to.
 */
function Key({binding}: {binding: KeyBinding}) {
    const {label, caption, color, customColor, customHighlight, highlight, disabled, press} = binding;
    return (
        <Button
            color={color}
            customColor={customColor}
            customHighlight={customHighlight}
            highlight={highlight}
            disabled={disabled}
            className={clsx(
                "h-full w-full rounded leading-[1.125rem]",
                color === "gray" ? "p-1.5" : "p-[calc(0.375rem+1px)]",
                disabled && "text-gray-500",
            )}
            onClick={press}
        >
            <ButtonLabel label={label} />
            {caption !== undefined && <p className="text-xs font-normal">{caption}</p>}
        </Button>
    );
}

export default Key;
