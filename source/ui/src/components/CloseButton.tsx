import {clsx} from "clsx";
import {closeMenu} from "../lib/store.ts";
import Button from "./Button.tsx";

// The vacs client's close key (pages/SettingsPage.tsx): a boxed cross. It closes the menu.
function CloseButton({className}: {className?: string}) {
    return (
        <Button color="gray" className={clsx("w-[4.5rem]", className ?? "h-full")} title="Close" onClick={closeMenu}>
            <svg width="26" height="26" viewBox="0 0 128 128" fill="none" className="w-full">
                <rect x="4" y="4" width="120" height="120" stroke="black" strokeWidth="14" />
                <path d="M98 30L30 98" stroke="black" strokeWidth="12" />
                <path d="M30 30L98 98" stroke="black" strokeWidth="12" />
            </svg>
        </Button>
    );
}

export default CloseButton;
