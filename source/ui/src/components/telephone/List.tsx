import {clsx} from "clsx";
import {type ReactNode, useEffect, useRef, useState} from "react";

const HEADER_REM = 2;
const ROW_REM = 2.75;

/**
 * A list as the vacs client's (components/ui/List.tsx): a header, rows with lines between them, the chosen row in
 * blue, and arrow keys down the right that move the rows a step at a time. As many rows as fit show; the rest of the
 * space is empty rows. The page never scrolls.
 */
function List<T>(props: {
    items: T[];
    /** The chosen row, or rows: an index, or a test of each row's index (for lists that choose several). */
    selected: number | ((index: number) => boolean);
    onSelect: (index: number) => void;
    header: {title: string; className?: string}[];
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
    const rows = Math.max(1, Math.floor((height - HEADER_REM * rem) / (ROW_REM * rem + 1)));
    const maxOffset = Math.max(0, props.items.length - rows);
    const start = Math.min(offset, maxOffset);

    const cell = (selected: boolean, empty: boolean) =>
        clsx(
            "px-1 flex items-center font-semibold min-w-0",
            selected && !empty ? "bg-blue-700 text-white" : "bg-yellow-50",
        );

    return (
        <div className={clsx("flex flex-row gap-px bg-gray-500 border border-gray-500", props.className)}>
            <div
                ref={ref}
                className="flex-1 min-w-0 h-full grid gap-px content-start overflow-hidden"
                style={{
                    gridTemplateColumns: props.columns.join(" "),
                    gridTemplateRows: `${HEADER_REM}rem repeat(${rows}, ${ROW_REM}rem)`,
                }}
            >
                {props.header.map((h, index) => (
                    <div
                        key={index}
                        className={clsx("bg-gray-300 flex justify-center items-center font-bold", h.className)}
                    >
                        {h.title}
                    </div>
                ))}
                {Array.from({length: rows}, (_, n) => {
                    const index = start + n;
                    const item = props.items[index];
                    const selected =
                        typeof props.selected === "function" ? props.selected(index) : index === props.selected;
                    const cells = item === undefined ? props.columns.map(() => null) : props.row(item);
                    return cells.map((content, column) => (
                        <div
                            key={`${n}/${column}`}
                            className={cell(selected, item === undefined)}
                            onClick={item === undefined ? undefined : () => props.onSelect(index)}
                        >
                            {content}
                        </div>
                    ));
                })}
            </div>
            <div className="w-16 h-full shrink-0 flex flex-col gap-px">
                <ArrowKey direction="up" enabled={start > 0} onClick={() => setOffset(Math.max(0, start - 1))} />
                <div className="flex-1 bg-gray-300" />
                <ArrowKey
                    direction="down"
                    enabled={start < maxOffset}
                    onClick={() => setOffset(Math.min(maxOffset, start + 1))}
                />
            </div>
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
