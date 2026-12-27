import {clsx} from "clsx";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";

// A tab: a key under its page (side "bottom") or down its right (side "right"). It reaches across the gap up to the
// page's edge, and no further. The edge against the page is flat: square corners and no bevel. The chosen tab is flat
// all over, in the selected colour, unless a menu covers the page, when no tab is chosen. Tabs along the bottom narrow to
// fit.
function TabButton(props: {
    label: string;
    active: boolean;
    hidden: boolean;
    side?: "bottom" | "right";
    /** Blue, for something going on in its page while another is shown. */
    isHighlighted?: boolean;
    /** Green, for something its page monitors being received, such as an ATIS. */
    isMonitoring?: boolean;
    onClick?: () => void;
}) {
    const isChosen = props.active && !props.hidden;
    const right = props.side === "right";

    let background: string | undefined;
    if (isChosen) background = VSCS_COLOURS.selected;
    else if (props.isMonitoring) background = VSCS_COLOURS.activeFrequency;
    else if (props.isHighlighted) background = "#5B95F9";

    return (
        <div className={clsx("relative", right ? "shrink-0 flex-1 min-h-0 max-h-20 w-full" : "w-24 min-w-0 h-full")}>
            <button
                className={clsx(
                    "absolute font-semibold leading-5 border-[3px] px-1.5 outline outline-1 outline-black -outline-offset-1",
                    "flex flex-col justify-center items-center",
                    // Across the gap between the tabs and the page (App's gap-1 and pt-2), up to the page's edge
                    right
                        ? "-left-1 w-[calc(100%+0.25rem)] h-full rounded-r-md border-l-0"
                        : "-top-2 h-[calc(100%+0.5rem)] w-full rounded-b-md border-t-0",
                    isChosen
                        ? "border-transparent text-white"
                        : clsx(
                              "border-r-gray-700 border-b-gray-700 active:border-r-gray-100 active:border-b-gray-100",
                              background === undefined && "bg-gray-300",
                              right
                                  ? "border-t-gray-100 active:border-t-gray-700"
                                  : "border-l-gray-100 active:border-l-gray-700",
                          ),
                )}
                style={background === undefined ? undefined : {backgroundColor: background}}
                disabled={isChosen}
                onClick={props.onClick}
            >
                {props.label.split(" ").map((word, index) => (
                    <p key={index} className="max-w-full truncate">
                        {word}
                    </p>
                ))}
            </button>
        </div>
    );
}

export default TabButton;
