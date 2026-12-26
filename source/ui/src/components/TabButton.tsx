import {clsx} from "clsx";
import {VSCS_COLOURS} from "../lib/vscs-colours.ts";

// A tab: a flat key under its page (side "bottom") or down its right (side "right"), as on the real console. The chosen
// tab is in the selected colour, unless a menu covers the page, when no tab is chosen. Tabs along the bottom narrow to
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
        <div className={clsx("relative", right ? "shrink-0 flex-1 min-h-0 max-h-20 w-full py-0.5" : "w-24 min-w-0 h-full px-0.5")}>
            <button
                className={clsx(
                    "w-full h-full font-semibold leading-5 px-1.5 rounded-md border-[3px]",
                    "flex flex-col justify-center items-center",
                    "border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700",
                    "active:border-t-gray-700 active:border-l-gray-700 active:border-r-gray-100 active:border-b-gray-100",
                    background === undefined && "bg-gray-300",
                    isChosen && "text-white",
                )}
                style={background === undefined ? undefined : {backgroundColor: background}}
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
