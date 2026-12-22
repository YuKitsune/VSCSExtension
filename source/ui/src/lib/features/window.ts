import type {EventHandlers} from "./feature.ts";

/** The UI is in the vatSys window (?desktop), not a browser. */
export const isDesktopWindow = new URLSearchParams(window.location.search).has("desktop");

/** The UI's own view of the window, kept when the link to the extension drops. */
export type WindowState = {
    /** The zoom of the UI, where 1 is the size of the vacs client. */
    zoom: number;
    /** The window, or the browser, is full screen. */
    fullscreen: boolean;
    /** The vatSys window is kept above other windows. */
    alwaysOnTop: boolean;
    /** The vatSys window is shrunk to one key (mini mode). */
    mini: boolean;
};

export const windowInitial: WindowState = {
    zoom: 1,
    fullscreen: false,
    alwaysOnTop: false,
    mini: false,
};

export const windowEvents: EventHandlers<WindowState> = {
    // Only about the vatSys window. A browser follows its own full screen.
    "window:fullscreen": payload => (isDesktopWindow ? {fullscreen: payload as boolean} : undefined),
    "window:mini": payload => (isDesktopWindow ? {mini: payload as boolean} : undefined),
    "window:always_on_top": payload => ({alwaysOnTop: payload as boolean}),
};
