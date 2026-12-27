import plugin from "tailwindcss/plugin";
import flattenColorPaletteModule from "tailwindcss/lib/util/flattenColorPalette";

const flattenColorPalette = flattenColorPaletteModule.default ?? flattenColorPaletteModule;

// The corner radii of a bevelled key, from its radius r: each corner is rounded unless it is squared
const corners = r =>
    ["tl", "tr", "br", "bl"].map(corner => `calc(var(--bevel-${corner}) * ${r})`).join(" ");

// The surface's radius: the key's, less the bevel's width, so the bevel is as wide round the corners as along the sides
const surfaceRadius = "max(0px, var(--bevel-r) - var(--bevel-width))";

/**
 * A key's bevel: light along its top and left, dark along its bottom and right, rather than borders, which Chromium
 * draws a whole number of screen pixels wide (a 3px border stays 3 pixels from 80% to 130% zoom). Behind the children,
 * ::before is the base, a hard diagonal from the light colour to the dark with a 1px black edge, in the key's shape;
 * ::after is the key's surface (its own background colour) on top of it, inset by the bevel's width, with its corners
 * rounded to match. Both scale with the zoom.
 *
 * The bevel sets the key's corners, so give it no rounded class:
 * - bevel-r, bevel-r-md, ...: its radius, as Tailwind's rounded ones (bevel alone is bevel-r).
 * - bevel-square-tl, -tr, -br, -bl: a square corner.
 * - bevel-2, bevel-3, bevel-4: the bevel's width in px (bevel alone is 2px).
 * - bevel-light-{colour}, bevel-dark-{colour}: its colours (any of the theme's, or bevel-light-[#rrggbb]).
 * - bevel-flat-l, bevel-flat-t: no bevel and square corners on the left or the top, as a tab has where it meets its
 *   panel.
 * - bevel-no-edge: no black edge.
 * - bevel-surface: for a child with a background, which would cover the surface's rounded corners: it gets them too.
 *   Pad the key as wide as the bevel.
 *
 * Not for a select or an input, which have no ::before.
 */
const bevel = plugin(({addUtilities, matchUtilities, theme}) => {
    addUtilities({
        ".bevel": {
            "--bevel-width": "2px",
            "--bevel-r": theme("borderRadius.DEFAULT"),
            "--bevel-light": "transparent",
            "--bevel-dark": "transparent",
            "--bevel-edge": "#000",
            "--bevel-l": "1",
            "--bevel-t": "1",
            "--bevel-tl": "1",
            "--bevel-tr": "1",
            "--bevel-br": "1",
            "--bevel-bl": "1",
            "border-radius": corners("var(--bevel-r)"),
            // Its own stacking context, so the base and the surface stay behind its children but over its background
            isolation: "isolate",
        },
        // Positioned for the base and the surface, unless it is already (no specificity, so absolute and fixed win)
        ":where(.bevel)": {position: "relative"},
        ".bevel::before, .bevel::after": {
            content: '""',
            position: "absolute",
            "z-index": "-1",
            "pointer-events": "none",
        },
        ".bevel::before": {
            inset: "0",
            "border-radius": "inherit",
            background: "linear-gradient(to bottom right, var(--bevel-light) 50%, var(--bevel-dark) 50%)",
            "box-shadow": "inset 0 0 0 1px var(--bevel-edge)",
        },
        ".bevel::after": {
            inset:
                "calc(var(--bevel-t) * var(--bevel-width)) var(--bevel-width) var(--bevel-width) calc(var(--bevel-l) * var(--bevel-width))",
            "border-radius": corners(surfaceRadius),
            "background-color": "inherit",
        },
        ".bevel-surface": {
            "border-radius": corners(surfaceRadius),
            overflow: "hidden",
        },
        ".bevel-flat-l": {"--bevel-l": "0", "--bevel-tl": "0", "--bevel-bl": "0"},
        ".bevel-flat-t": {"--bevel-t": "0", "--bevel-tl": "0", "--bevel-tr": "0"},
        ".bevel-square-tl": {"--bevel-tl": "0"},
        ".bevel-square-tr": {"--bevel-tr": "0"},
        ".bevel-square-br": {"--bevel-br": "0"},
        ".bevel-square-bl": {"--bevel-bl": "0"},
        ".bevel-no-edge": {"--bevel-edge": "transparent"},
    });
    matchUtilities({"bevel-r": value => ({"--bevel-r": value})}, {values: theme("borderRadius")});
    matchUtilities(
        {bevel: value => ({"--bevel-width": value})},
        {values: {2: "2px", 3: "3px", 4: "4px"}},
    );
    matchUtilities(
        {
            "bevel-light": value => ({"--bevel-light": value}),
            "bevel-dark": value => ({"--bevel-dark": value}),
        },
        {values: flattenColorPalette(theme("colors")), type: "color"},
    );
});

/** @type {import('tailwindcss').Config} */
export default {
    content: ["./index.html", "./src/**/*.{ts,tsx}"],
    theme: {
        extend: {},
    },
    plugins: [bevel],
};
