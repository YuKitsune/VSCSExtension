import type {ButtonColor, ButtonHighlightColor} from "../components/Button.tsx";
import type {CoordinationLine, LineColours} from "./types.ts";

// From the vacs client (utils/call-state-colors.ts), so that keys show call states in the same colours.

export type CallStateColorParams = {
    inCall: boolean;
    isCalling: boolean;
    beingCalled: boolean;
    isRejected: boolean;
    isError: boolean;
    prio: boolean;
    blink: boolean;
};

export type CallStateColors = {
    color: ButtonColor;
    highlight: ButtonHighlightColor | undefined;
};

export function getCallStateColors({
    inCall,
    isCalling,
    beingCalled,
    isRejected,
    isError,
    prio,
    blink,
}: CallStateColorParams): CallStateColors {
    const backgroundColor: ButtonHighlightColor = "gray";

    let color: ButtonColor;

    if (inCall) {
        color = prio ? "yellow" : "green";
    } else if (isCalling) {
        color = blink ? (prio ? "yellow" : "green") : backgroundColor;
    } else if (beingCalled && prio) {
        color = blink ? "yellow" : backgroundColor;
    } else if (isRejected && blink) {
        color = "green";
    } else if (isError && blink) {
        color = "red";
    } else {
        color = backgroundColor;
    }

    let highlight: ButtonHighlightColor | undefined;

    if (isCalling && prio) {
        highlight = blink ? "green" : backgroundColor;
    } else if (beingCalled || isRejected || (inCall && prio)) {
        highlight = "green";
    } else {
        highlight = undefined;
    }

    return {color, highlight};
}

export type LineKeyColors = CallStateColors & {
    /** The key's colour from the vatSys profile, in place of color. */
    custom: string | undefined;
    /** The colour inside the key's frame, from the vatSys profile. */
    customHighlight?: string;
};

/**
 * The colours of a line's key. Hotlines and coldlines use the vatSys profile's colours (Colours.xml), as vatSys's own
 * VSCS does: the closed colour, the open colour when connected, and the open colour flashing while ringing (either
 * way). A busy line, whose call the other end rejected, has its frame flash the open colour around the closed colour, as in
 * the reference VCS ("frame blinking, background idle"). Monitor lines, which the profile has no colours for, show call
 * states as in the vacs client.
 */
export function lineColors(line: CoordinationLine, blink: boolean, colours: LineColours): LineKeyColors {
    if (line.type === "hotline" || line.type === "coldline") {
        const closed = line.type === "hotline" ? colours.hotline : colours.coldline;
        const open = line.type === "hotline" ? colours.openHotline : colours.openColdline;
        if (line.busy) {
            return {color: "cyan", highlight: undefined, custom: blink ? open : closed, customHighlight: closed};
        }

        const ringing = line.state === "incoming" || line.state === "outgoing";
        const custom = line.state === "connected" || (ringing && blink) ? open : closed;
        return {color: "cyan", highlight: undefined, custom};
    }

    return {
        ...getCallStateColors({
            inCall: line.state === "connected",
            isCalling: line.state === "incoming",
            beingCalled: line.state === "outgoing",
            isRejected: line.busy,
            isError: false,
            prio: false,
            blink,
        }),
        custom: undefined,
    };
}
