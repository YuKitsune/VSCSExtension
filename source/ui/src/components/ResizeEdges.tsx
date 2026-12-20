import type {CSSProperties, MouseEvent} from "react";
import {isDesktopWindow, setError, useVscsStore} from "../lib/store.ts";
import {transport} from "../lib/transport.ts";

type Edge = "left" | "right" | "top" | "bottom" | "top-left" | "top-right" | "bottom-left" | "bottom-right";

// How far in from the window's edges a press resizes it. Corners reach further, so they are easier to hit.
const EDGE = "6px";
const CORNER = "12px";

const EDGES: {edge: Edge; cursor: string; style: CSSProperties}[] = [
    {edge: "top", cursor: "ns-resize", style: {top: 0, left: CORNER, right: CORNER, height: EDGE}},
    {edge: "bottom", cursor: "ns-resize", style: {bottom: 0, left: CORNER, right: CORNER, height: EDGE}},
    {edge: "left", cursor: "ew-resize", style: {left: 0, top: CORNER, bottom: CORNER, width: EDGE}},
    {edge: "right", cursor: "ew-resize", style: {right: 0, top: CORNER, bottom: CORNER, width: EDGE}},
    {edge: "top-left", cursor: "nwse-resize", style: {top: 0, left: 0, width: CORNER, height: CORNER}},
    {edge: "bottom-right", cursor: "nwse-resize", style: {bottom: 0, right: 0, width: CORNER, height: CORNER}},
    {edge: "top-right", cursor: "nesw-resize", style: {top: 0, right: 0, width: CORNER, height: CORNER}},
    {edge: "bottom-left", cursor: "nesw-resize", style: {bottom: 0, left: 0, width: CORNER, height: CORNER}},
];

// The vatSys window has no frame, so invisible strips along its edges resize it: pressing one asks the extension to
// start Windows' own resize, as a frame would. Not in a browser, nor in full screen.
function ResizeEdges() {
    const fullscreen = useVscsStore(state => state.fullscreen);
    if (!isDesktopWindow || fullscreen) return null;

    const begin = (event: MouseEvent, edge: Edge) => {
        if (event.button !== 0) return;
        event.preventDefault();
        transport.invoke("window_resize", {edge}).catch(setError);
    };

    return (
        <>
            {EDGES.map(({edge, cursor, style}) => (
                <div
                    key={edge}
                    data-no-drag
                    className="fixed z-[60]"
                    style={{...style, cursor}}
                    onMouseDown={e => begin(e, edge)}
                />
            ))}
        </>
    );
}

export default ResizeEdges;
