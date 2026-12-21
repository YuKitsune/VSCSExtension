import {clsx} from "clsx";
import {type PointerEvent, type ReactNode, useEffect, useRef, useState} from "react";

const HEADER_REM = 2;
const ROW_REM = 2.75;

/**
 * A list as the vacs client's (components/ui/List.tsx): a header (if given), rows with lines between them, the chosen
 * row in blue, and down the right arrow keys that move the rows a step at a time, with a scroll bar between them to
 * drag (or press above or below it, a page at a time). A mouse wheel moves the rows too. As many rows as fit show,
 * stretched to fill the height; the rest are empty rows. The page never scrolls. The lines are each cell's right and
 * bottom borders, not gaps between the cells: Chromium rounds a border to whole screen pixels, so at any zoom or display
 * scale every line is as thick as the others, where a 1px gap comes out thicker for some rows and gone for some columns.
 */
function List<T>(props: {
    items: T[];
    /** The chosen row, or rows: an index, or a test of each row's index (for lists that choose several). */
    selected: number | ((index: number) => boolean);
    onSelect: (index: number) => void;
    /** A double press on a row, such as to play it. */
    onActivate?: (index: number) => void;
    /** A row's background, when it is not chosen, in place of the usual. */
    background?: (item: T) => string | undefined;
    /** A row to bring into view when it changes, such as the one playing. */
    reveal?: number;
    header?: {title: string; className?: string}[];
    /** The width of each column, as CSS grid tracks. */
    columns: string[];
    /** The cells of a row, one for each column. */
    row: (item: T) => ReactNode[];
    className?: string;
}) {
    const ref = useRef<HTMLDivElement>(null);
    const [height, setHeight] = useState(0);
    const [offset, setOffset] = useState(0);

    useEffect(() => {
        const element = ref.current;
        if (element === null) return;

        const observer = new ResizeObserver(entries => setHeight(entries[0].contentRect.height));
        observer.observe(element);
        return () => observer.disconnect();
    }, []);

    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    const headerRem = props.header === undefined ? 0 : HEADER_REM;
    const rows = Math.max(1, Math.floor((height - headerRem * rem) / (ROW_REM * rem)));

    const reveal = props.reveal;
    useEffect(() => {
        if (reveal === undefined || reveal < 0) return;
        setOffset(current => (reveal < current ? reveal : reveal >= current + rows ? reveal - rows + 1 : current));
    }, [reveal, rows]);

    const maxOffset = Math.max(0, props.items.length - rows);
    const start = Math.min(offset, maxOffset);

    const cell = (selected: boolean, item: T | undefined) =>
        clsx(
            "px-1 flex items-center font-semibold min-w-0 border-r border-b border-gray-500",
            selected && item !== undefined
                ? "bg-blue-700 text-white"
                : ((item !== undefined ? props.background?.(item) : undefined) ?? "bg-yellow-50"),
        );

    return (
        <div className={clsx("flex flex-row border-l border-t border-gray-500", props.className)}>
            <div
                ref={ref}
                className="flex-1 min-w-0 h-full grid overflow-hidden"
                onWheel={e => setOffset(Math.max(0, Math.min(maxOffset, start + Math.sign(e.deltaY) * 3)))}
                style={{
                    gridTemplateColumns: props.columns.join(" "),
                    gridTemplateRows: `${props.header === undefined ? "" : `${HEADER_REM}rem `}repeat(${rows}, minmax(0, 1fr))`,
                }}
            >
                {props.header?.map((h, index) => (
                    <div
                        key={index}
                        className={clsx(
                            "bg-gray-300 flex justify-center items-center font-bold border-r border-b border-gray-500",
                            h.className,
                        )}
                    >
                        {h.title}
                    </div>
                ))}
                {Array.from({length: rows}, (_, n) => {
                    const index = start + n;
                    const item = props.items[index];
                    // Only rows with an item can be chosen: the empty rows that fill the list are not asked about
                    const selected =
                        item !== undefined &&
                        (typeof props.selected === "function" ? props.selected(index) : index === props.selected);
                    const cells = item === undefined ? props.columns.map(() => null) : props.row(item);
                    return cells.map((content, column) => (
                        <div
                            key={`${n}/${column}`}
                            className={cell(selected, item)}
                            onClick={item === undefined ? undefined : () => props.onSelect(index)}
                            onDoubleClick={
                                item === undefined || props.onActivate === undefined
                                    ? undefined
                                    : () => props.onActivate?.(index)
                            }
                        >
                            {content}
                        </div>
                    ));
                })}
            </div>
            <div className="w-16 h-full shrink-0 flex flex-col border-r border-b border-gray-500">
                <ArrowKey direction="up" enabled={start > 0} onClick={() => setOffset(Math.max(0, start - 1))} />
                <ScrollBar
                    rows={rows}
                    items={props.items.length}
                    start={start}
                    onScroll={offset => setOffset(Math.max(0, Math.min(maxOffset, offset)))}
                />
                <ArrowKey
                    direction="down"
                    enabled={start < maxOffset}
                    onClick={() => setOffset(Math.min(maxOffset, start + 1))}
                />
            </div>
        </div>
    );
}

// The bar between the arrow keys: its thumb is as long, and as far down, as the rows shown are of them all. Dragging it
// moves the rows with it; pressing above or below it moves them a page. Without more rows than fit, it is empty.
function ScrollBar(props: {rows: number; items: number; start: number; onScroll: (offset: number) => void}) {
    const track = useRef<HTMLDivElement>(null);
    const drag = useRef<{y: number; start: number} | undefined>(undefined);
    const scrollable = props.items > props.rows;
    const size = scrollable ? props.rows / props.items : 1;
    const top = scrollable ? props.start / props.items : 0;

    // Rows per pixel of the track
    const scale = () => props.items / Math.max(1, track.current?.clientHeight ?? 1);

    const onTrack = (e: PointerEvent<HTMLDivElement>) => {
        if (!scrollable || e.target !== e.currentTarget) return;
        const rect = e.currentTarget.getBoundingClientRect();
        const above = e.clientY - rect.top < top * rect.height;
        props.onScroll(props.start + (above ? -props.rows : props.rows));
    };

    return (
        <div
            ref={track}
            className="relative flex-1 min-h-0 bg-gray-300 border-y border-gray-500 touch-none"
            onPointerDown={onTrack}
        >
            {scrollable && (
                <div
                    className="absolute inset-x-1 min-h-8 bg-gray-400 border-2 border-t-gray-100 border-l-gray-100 border-r-gray-700 border-b-gray-700 rounded cursor-grab active:cursor-grabbing"
                    style={{top: `${top * 100}%`, height: `${size * 100}%`}}
                    onPointerDown={e => {
                        e.currentTarget.setPointerCapture(e.pointerId);
                        drag.current = {y: e.clientY, start: props.start};
                    }}
                    onPointerMove={e => {
                        if (drag.current === undefined) return;
                        props.onScroll(drag.current.start + Math.round((e.clientY - drag.current.y) * scale()));
                    }}
                    onPointerUp={() => (drag.current = undefined)}
                    onPointerCancel={() => (drag.current = undefined)}
                />
            )}
        </div>
    );
}

// The vacs client's arrow keys at the ends of a list
function ArrowKey(props: {direction: "up" | "down"; enabled: boolean; onClick: () => void}) {
    const fill = props.enabled ? "black" : "#6A7282";

    return (
        <button
            className="relative bg-gray-300 shrink-0 disabled:cursor-not-allowed"
            style={{height: `${ROW_REM}rem`}}
            disabled={!props.enabled}
            title={props.direction === "up" ? "Up" : "Down"}
            onClick={props.onClick}
        >
            <svg
                className={clsx(
                    "absolute h-[70%] max-w-[70%] top-1/2 -translate-y-1/2 left-1/2 -translate-x-1/2",
                    props.direction === "down" && "rotate-180",
                )}
                viewBox="0 0 125 89"
                fill="none"
            >
                <path d="M62.5 0L120 60H5L62.5 0Z" fill={fill} />
                <path
                    d="M63.2217 26.3076L120.722 86.3076L122.344 88H2.65625L4.27832 86.3076L61.7783 26.3076L62.5 25.5547L63.2217 26.3076Z"
                    fill={fill}
                    stroke="#D1D5DC"
                    strokeWidth="2"
                />
            </svg>
        </button>
    );
}

export default List;
