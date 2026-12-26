import {clsx} from "clsx";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";

// A tab from the vacs client (components/ui/TabButton.tsx), flat. It reaches across the gap into the page it belongs to:
// up from below it (side "bottom"), or left from its right (side "right"). The others lie under the page (the pages are
// z-10), so they seem to come out from beneath its edge. The chosen tab, in the selected colour, lies over the page and
// its border, with no edge on the page's side (the outline there is clipped off: it reaches 2px past the border to allow
// for that). Unless a menu covers the page, when no tab is chosen. Tabs along the bottom narrow to fit.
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
    const isJoined = props.active && !props.hidden;
    const right = props.side === "right";

    let background: string | undefined;
    if (isJoined) background = VSCS_COLOURS.selected;
    else if (props.isMonitoring) background = VSCS_COLOURS.activeFrequency;
    else if (props.isHighlighted) background = "#5B95F9";

    return (
        <div className={clsx("relative", right ? "shrink-0 flex-1 min-h-0 max-h-20 w-full" : "w-24 min-w-0 h-full")}>
            <button
                className={clsx(
                    "absolute font-semibold leading-5 border-4 outline outline-2 outline-gray-700 -outline-offset-2 px-1.5",
                    "flex flex-col justify-center items-center",
                    right
                        ? "-left-[calc(0.25rem+4px)] w-[calc(100%+0.25rem+4px)] h-full rounded-r-lg border-l-0"
                        : "-top-[calc(0.5rem+4px)] h-[calc(100%+0.5rem+4px)] w-full rounded-b-lg border-t-0",
                    isJoined
                        ? clsx(
                              "z-20 border-transparent text-white",
                              right ? "[clip-path:inset(0_0_0_2px)]" : "[clip-path:inset(2px_0_0_0)]",
                          )
                        : clsx(
                              "z-0 border-r-gray-700 border-b-gray-700 active:border-r-gray-100 active:border-b-gray-100",
                              background === undefined && "bg-gray-300",
                              right
                                  ? "border-t-gray-100 active:border-t-gray-700"
                                  : "border-l-gray-100 active:border-t-gray-700 active:border-l-gray-700",
                          ),
                )}
                style={background === undefined ? undefined : {backgroundColor: background}}
                disabled={isJoined}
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
