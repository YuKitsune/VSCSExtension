import {useEffect, useRef, useState} from "react";
import MainPageContainer from "../components/MainPageContainer.tsx";
import {useVscsStore} from "../lib/store.ts";
import PhonePage from "./PhonePage.tsx";
import RadioPage, {MAX_FREQUENCIES} from "./RadioPage.tsx";

// The radio panel's layout beside the keys (RadioPage, split): frequency objects 10rem wide and 6.188rem high, 0.5rem
// apart, inside 0.375rem of padding and the frame's borders (1px and 2px).
const OBJECT_WIDTH_REM = 10;
const OBJECT_HEIGHT_REM = 6.188;
const GAP_REM = 0.5;
const PADDING_REM = 0.375;
const BORDERS_PX = 3;
const MAX_COLUMNS = 2;

// The default page, as the vacs client's split view (pages/SplitPage.tsx): the frequencies on the left, and the
// chosen tab's direct access keys on the right. The frequencies take as many columns as they need, up to two, and the
// keys the rest.
function SplitPage() {
    const stations = useVscsStore(state => state.stations);
    const {ref, count} = useRadioColumns(stations.length + (stations.length < MAX_FREQUENCIES ? 1 : 0));

    const width =
        `calc(${count} * ${OBJECT_WIDTH_REM}rem + ${count - 1} * ${GAP_REM}rem` +
        ` + ${2 * PADDING_REM}rem + ${BORDERS_PX}px)`;

    return (
        <div ref={ref} className="w-full h-full flex flex-row gap-1">
            <MainPageContainer width={width}>
                <RadioPage split />
            </MainPageContainer>
            <MainPageContainer>
                <PhonePage split />
            </MainPageContainer>
        </div>
    );
}

// How many columns the radio panel needs for its items (frequencies, and the Add tile) at the page's height
function useRadioColumns(items: number) {
    const ref = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const space = height - BORDERS_PX - 2 * PADDING_REM * rem + GAP_REM * rem;
    const perColumn = height > 0 ? Math.max(1, Math.floor(space / ((OBJECT_HEIGHT_REM + GAP_REM) * rem))) : 4;
    const count = Math.min(MAX_COLUMNS, Math.max(1, Math.ceil(items / perColumn)));

    return {ref, count};
}

export default SplitPage;
