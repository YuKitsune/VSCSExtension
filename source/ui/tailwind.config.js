import plugin from "tailwindcss/plugin";
import flattenColorPaletteModule from "tailwindcss/lib/util/flattenColorPalette";

const flattenColorPalette = flattenColorPaletteModule.default ?? flattenColorPaletteModule;

/**
 * A key's bevel: light along its top and left, dark along its bottom and right, drawn as inset box shadows rather than
 * borders. Chromium draws a border a whole number of screen pixels wide, so a 3px border stays 3 pixels from 80% to 130%
 * zoom; a shadow scales with the zoom.
 *
 * bevel-2, bevel-3, bevel-4: its width in px (bevel alone is 2px). bevel-light-{colour} and bevel-dark-{colour}: its
 * colours (any of the theme's, or bevel-light-[#rrggbb]). bevel-flat-l and bevel-flat-t: no light edge on the left
 * or the top, as a tab has on the side that meets its panel. A bevel is drawn under the element's children, so give it
 * padding as wide as the bevel if a child has a background.
 */
const bevel = plugin(({addUtilities, matchUtilities, theme}) => {
    addUtilities({
        ".bevel": {
            "--bevel-width": "2px",
            "--bevel-light": "transparent",
            "--bevel-dark": "transparent",
            "--bevel-l": "1",
            "--bevel-t": "1",
            "box-shadow":
                "inset calc(var(--bevel-l) * var(--bevel-width)) calc(var(--bevel-t) * var(--bevel-width)) 0 var(--bevel-light), " +
                "inset calc(-1 * var(--bevel-width)) calc(-1 * var(--bevel-width)) 0 var(--bevel-dark)",
        },
        ".bevel-flat-l": {"--bevel-l": "0"},
        ".bevel-flat-t": {"--bevel-t": "0"},
    });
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
