import type {CoordinationLine, LineKey} from "./types.ts";

/** A line's key on a direct access tab, at its cell (from 0 at the top left). */
export type DirectAccessKey = {
    line: LineKey;
    row: number;
    column: number;
};

/** A page of direct access keys, chosen by its tab: a grid of rows by columns, some cells holding a key. */
export type DirectAccessTab = {
    id: string;
    label: string;
    rows: number;
    columns: number;
    keys: DirectAccessKey[];
};

/** The rows of each direct access tab's grid. */
const ROWS = 6;

/** The columns of each direct access tab's grid. */
const COLUMNS = 5;

/**
 * The direct access tabs for the lines: a COORD tab with every line, in the extension's order, each in the next cell
 * down each column and then across, as the vacs client fills its direct access pages. When the grid is full, the rest
 * go on to more tabs after it ("COORD 2", ...). With no lines there is no tab.
 */
export function directAccessTabs(lines: CoordinationLine[]): DirectAccessTab[] {
    const perTab = ROWS * COLUMNS;
    const tabs: DirectAccessTab[] = [];
    for (let start = 0; start < lines.length; start += perTab) {
        const number = tabs.length + 1;
        const keys: DirectAccessKey[] = lines.slice(start, start + perTab).map((line, cell) => ({
            line: line.key,
            row: cell % ROWS,
            column: Math.floor(cell / ROWS),
        }));
        tabs.push({
            id: number === 1 ? "coord" : `coord-${number}`,
            label: number === 1 ? "COORD" : `COORD ${number}`,
            rows: ROWS,
            columns: COLUMNS,
            keys,
        });
    }
    return tabs;
}
