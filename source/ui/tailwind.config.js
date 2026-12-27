import plugin from "tailwindcss/plugin";
import flattenColorPaletteModule from "tailwindcss/lib/util/flattenColorPalette";

const flattenColorPalette = flattenColorPaletteModule.default ?? flattenColorPaletteModule;

// The corner radii of a bevelled key, from its radius r: each corner is rounded unless it is squared
const corners = r =>
    ["tl", "tr", "br", "bl"].map(corner => `calc(var(--bevel-${corner}) * ${r})`).join(" ");

// The bevel's inside radius: the key's, less the bevel's width, so it is as wide round the corners as along the sides
const surfaceRadius = "max(0px, var(--bevel-r) - var(--bevel-width))";

/**
 * A key's bevel, drawn rather than made of borders, which Chromium draws a whole number of screen pixels wide (a 3px
 * border stays 3 pixels from 80% to 130% zoom). Every layer scales with the zoom. From the bottom up:
 * - The key's own background: its surface.
 * - ::before, the base: light along the top and left and dark along the bottom and right, meeting at 45° in the other
 *   two corners whatever the key's shape. It is masked to a ring as wide as the bevel, whose inside corners are the
 *   key's less the bevel's width, so the bevel is as wide round the corners as along the sides.
 * - The key's children.
 * - ::after, the frame, over the children: a ring FRAME_WIDTH wide inside the key's edge, in the frame colour
 *   (transparent unless set), and over it the 1px black edge. Both take the key's rounded corners.
 *
 * Every key's bevel is the same width (BEVEL_WIDTH), its frame the same width (FRAME_WIDTH), and its corners the same
 * radius (BEVEL_RADIUS), so give it no rounded class:
 * - bevel-square-tl, -tr, -br, -bl: a square corner.
 * - bevel-light-{colour}, bevel-dark-{colour}: the bevel's colours (any of the theme's, or bevel-light-[#rrggbb]).
 * - frame-{colour}: the frame's colour, as a selected key has.
 * - bevel-flat-l, bevel-flat-t: no bevel, black edge or rounded corners on the left or the top, as a tab has where it
 *   meets its panel. The bevels either side run on to that edge.
 * - bevel-no-edge: no black edge.
 * - bevel-surface: for a child with a background, which would cover the bevel's inside corners: it gets them too. Pad
 *   the key as wide as the bevel.
 *
 * Not for a select or an input, which have no ::before.
 */
const BEVEL_WIDTH = "3px";
const FRAME_WIDTH = "9px";
const BEVEL_RADIUS = "0.375rem";

// The base: a strip of each colour along each side, as deep as a corner (its radius and the bevel's width), and in the
// top right and bottom left a square that deep split at 45°. A flat side has no bevel, so the dark side's bevel runs
// on to its edge: the square there is all dark. Layers on top come first.
const solid = colour => `linear-gradient(${colour}, ${colour})`;
const mitre = light => `linear-gradient(to bottom right, ${light} 50%, var(--bevel-dark) 50%)`;
const BEVEL_BASE = [
    `${mitre("var(--bevel-tr-light)")} top right / var(--bevel-corner) var(--bevel-corner) no-repeat`,
    `${mitre("var(--bevel-bl-light)")} bottom left / var(--bevel-corner) var(--bevel-corner) no-repeat`,
    `${solid("var(--bevel-light)")} top left / 100% var(--bevel-corner) no-repeat`,
    `${solid("var(--bevel-light)")} top left / var(--bevel-corner) 100% no-repeat`,
    `${solid("var(--bevel-dark)")} bottom right / 100% var(--bevel-corner) no-repeat`,
    `${solid("var(--bevel-dark)")} bottom right / var(--bevel-corner) 100% no-repeat`,
].join(", ");

// The black edge, along each side but a flat one
const EDGE = [
    "inset 0 calc(var(--bevel-t) * 1px) 0 var(--bevel-edge)",
    "inset -1px 0 0 var(--bevel-edge)",
    "inset 0 -1px 0 var(--bevel-edge)",
    "inset calc(var(--bevel-l) * 1px) 0 0 var(--bevel-edge)",
];

const bevel = plugin(({addUtilities, matchUtilities, theme}) => {
    addUtilities({
        ".bevel": {
            "--bevel-width": BEVEL_WIDTH,
            "--bevel-r": BEVEL_RADIUS,
            "--bevel-light": "transparent",
            "--bevel-dark": "transparent",
            "--bevel-edge": "#000",
            "--bevel-l": "1",
            "--bevel-t": "1",
            "--bevel-tl": "1",
            "--bevel-tr": "1",
            "--bevel-br": "1",
            "--bevel-bl": "1",
            "--bevel-tr-light": "var(--bevel-light)",
            "--bevel-bl-light": "var(--bevel-light)",
            "--frame-colour": "transparent",
            "border-radius": corners("var(--bevel-r)"),
            // Its own stacking context, so the base stays over its background and the frame over its children
            isolation: "isolate",
        },
        // Positioned for the base and the frame, unless it is already (no specificity, so absolute and fixed win)
        ":where(.bevel)": {position: "relative"},
        ".bevel::before, .bevel::after": {
            content: '""',
            position: "absolute",
            inset: "0",
            "border-radius": "inherit",
            "pointer-events": "none",
        },
        ".bevel::before": {
            "z-index": "-1",
            "--bevel-corner": "calc(var(--bevel-r) + var(--bevel-width))",
            background: BEVEL_BASE,
            // Cut to a ring: the content box (inside the padding, its corners rounded less by the padding) is taken away
            padding:
                "calc(var(--bevel-t) * var(--bevel-width)) var(--bevel-width) var(--bevel-width) calc(var(--bevel-l) * var(--bevel-width))",
            "-webkit-mask": "linear-gradient(#000, #000) content-box, linear-gradient(#000, #000)",
            "-webkit-mask-composite": "xor",
            "mask-composite": "exclude",
            // The black edge here too, so the base's own outermost pixels are black: where the key sits on a fraction of
            // a pixel, the layers blend their edge pixels apart, and the bevel would show past the frame's edge
            "box-shadow": EDGE.join(", "),
        },
        ".bevel::after": {
            "z-index": "1",
            // The black edge, over the frame
            "box-shadow": [...EDGE, `inset 0 0 0 ${FRAME_WIDTH} var(--frame-colour)`].join(", "),
        },
        ".bevel-surface": {
            "border-radius": corners(surfaceRadius),
            overflow: "hidden",
        },
        ".bevel-flat-l": {
            "--bevel-l": "0",
            "--bevel-tl": "0",
            "--bevel-bl": "0",
            "--bevel-bl-light": "var(--bevel-dark)",
        },
        ".bevel-flat-t": {
            "--bevel-t": "0",
            "--bevel-tl": "0",
            "--bevel-tr": "0",
            "--bevel-tr-light": "var(--bevel-dark)",
        },
        ".bevel-square-tl": {"--bevel-tl": "0"},
        ".bevel-square-tr": {"--bevel-tr": "0"},
        ".bevel-square-br": {"--bevel-br": "0"},
        ".bevel-square-bl": {"--bevel-bl": "0"},
        ".bevel-no-edge": {"--bevel-edge": "transparent"},
    });
    matchUtilities(
        {
            "bevel-light": value => ({"--bevel-light": value}),
            "bevel-dark": value => ({"--bevel-dark": value}),
        },
        {values: flattenColorPalette(theme("colors")), type: "color"},
    );
    matchUtilities(
        {frame: value => ({"--frame-colour": value})},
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
