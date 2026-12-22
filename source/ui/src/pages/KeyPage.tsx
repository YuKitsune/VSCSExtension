import {type RefObject, useEffect, useRef, useState} from "react";
import Button from "../components/Button.tsx";
import Key from "../components/Key.tsx";
import {usePageKeys} from "../lib/keys.ts";
import {useVscsStore} from "../lib/store.ts";

/** The gap between keys, and around them, in rem: as in the vacs client's split view, beside the frequencies. */
const KEY_GAP_REM = 0.375;

/** The space above and below the keys, in rem: as around the frequency objects (RadioPage's p-1.5). */
const PADDING_Y_REM = 0.375;

/** The size of a key, in rem: square, and the same whatever the window's size, as the vacs client's split view. */
const KEY_REM = 5.5;

/** The grid until the page is measured, when the keys have none of their own: VatSysPagesLayout's. */
const DEFAULT_ROWS = 6;
const DEFAULT_COLUMNS = 5;

/**
 * A key page: the keys of the chosen tab and filter (whatever each is bound to), as on a VACS direct access page. The
 * keys are squares of a fixed size, in order, and fill the page down each column and then on into the next, as many rows
 * and columns as fit. When they do not all fit, the bottom-right cell is a key to the next page of them, on every page.
 */
function KeyPage() {
    const {keys, none, id, rows: keyRows, columns: keyColumns} = usePageKeys();
    const linked = useVscsStore(state => state.linked);
    const ref = useRef<HTMLDivElement>(null);
    const {width, height} = useSize(ref);
    // The page of keys shown: back to the first when the keys' tab or filter changes
    const [page, setPage] = useState({of: "", index: 0});

    if (none) {
        return (
            <div className="w-full h-full p-1 flex flex-col justify-center items-center text-slate-600 text-center">
                <p>{linked ? "No keys." : "Connecting to vatSys..."}</p>
            </div>
        );
    }

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const size = KEY_REM * rem;
    const gap = KEY_GAP_REM * rem;
    // Until the page is measured, the keys' own grid
    const rows =
        height > 0
            ? Math.max(1, Math.floor((height - 2 * PADDING_Y_REM * rem + gap) / (size + gap)))
            : (keyRows ?? DEFAULT_ROWS);
    const columns =
        width > 0 ? Math.max(1, Math.floor((width - gap) / (size + gap))) : (keyColumns ?? DEFAULT_COLUMNS);

    const cells = rows * columns;
    const perPage = keys.length > cells ? Math.max(1, cells - 1) : cells;
    const pages = Math.max(1, Math.ceil(keys.length / perPage));
    const index = page.of === id ? page.index % pages : 0;
    const shown = keys.slice(index * perPage, (index + 1) * perPage);

    const cell = (n: number) => ({gridRow: (n % rows) + 1, gridColumn: Math.floor(n / rows) + 1});

    return (
        <div className="relative w-full h-full">
            {/* Fills the page, whatever the keys, to measure it by */}
            <div ref={ref} className="absolute inset-0 pointer-events-none" />
            <div className="absolute inset-0 overflow-hidden">
                <div
                    className="w-min grid"
                    style={{
                        gridTemplateRows: `repeat(${rows}, ${size}px)`,
                        gridTemplateColumns: `repeat(${columns}, ${size}px)`,
                        gap: `${gap}px`,
                        padding: `${PADDING_Y_REM}rem ${gap}px`,
                    }}
                >
                    {shown.map((binding, n) => (
                        <div key={binding.id} className="min-h-0" style={cell(n)}>
                            <Key binding={binding} />
                        </div>
                    ))}
                    {pages > 1 && (
                        <div className="min-h-0" style={cell(cells - 1)}>
                            <Button
                                color="gray"
                                className="w-full h-full text-sm"
                                title="The next page of keys"
                                onClick={() => setPage({of: id, index: (index + 1) % pages})}
                            >
                                <p className="leading-5">
                                    NEXT
                                    <br />
                                    {index + 1}/{pages}
                                </p>
                            </Button>
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
}

// The element's size, following it as the window or the zoom changes. 0 until it has been measured. The element only
// exists once there are keys, so this looks again after each render.
function useSize(ref: RefObject<HTMLElement | null>) {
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

export default KeyPage;
