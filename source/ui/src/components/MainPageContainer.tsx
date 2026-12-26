import {clsx} from "clsx";
import type {ReactNode} from "react";

// The space of a page in the main area, from the vacs client (components/ui/MainPageContainer.tsx), without its frame or
// background: the keys stand on the VSCS itself, as on the real console. Without a width it takes the
// space left.
function MainPageContainer(props: {children: ReactNode; width?: string; className?: string}) {
    return (
        <div
            className={clsx(
                "relative z-10 h-full shrink-0 bg-transparent flex flex-row",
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
