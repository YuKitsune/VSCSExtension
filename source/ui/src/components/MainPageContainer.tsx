import {clsx} from "clsx";
import type {ReactNode} from "react";

// The frame of a page in the main area, from the vacs client (components/ui/MainPageContainer.tsx), in the VSCS's
// background colour, frame and all: the keys seem to stand on the VSCS itself, as on the real console, while the tabs
// still join the page. Without a width it takes the space left.
function MainPageContainer(props: {children: ReactNode; width?: string; className?: string}) {
    return (
        <div
            className={clsx(
                "relative z-10 h-full shrink-0 bg-gray-500 border-l border-t border-r-2 border-b-2 border-gray-500 rounded-sm flex flex-row",
                props.width === undefined && "flex-1 min-w-0",
                props.className,
            )}
            style={{width: props.width}}
        >
            {props.children}
        </div>
    );
}

export default MainPageContainer;
