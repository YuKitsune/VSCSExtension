import {type RefObject, useEffect, useState} from "react";

// The element's size, following it as the window or the zoom changes. 0 until it has been measured. The element may
// not exist yet, so this looks again after each render.
export function useSize(ref: RefObject<HTMLElement | null>) {
    const [width, setWidth] = useState(0);
    const [height, setHeight] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => {
            setWidth(entries[0].contentRect.width);
            setHeight(entries[0].contentRect.height);
        });
        observer.observe(element);
        return () => observer.disconnect();
    });

    return {width, height};
}
