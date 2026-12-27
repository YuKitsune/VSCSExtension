import plugin from "tailwindcss/plugin";
import flattenColorPaletteModule from "tailwindcss/lib/util/flattenColorPalette";

const flattenColorPalette = flattenColorPaletteModule.default ?? flattenColorPaletteModule;

/**
 * A key's bevel: light along its top and left, dark along its bottom and right, rather than borders, which Chromium
 * draws a whole number of screen pixels wide (a 3px border stays 3 pixels from 80% to 130% zoom). Behind the children,
 * ::before is the base, a hard diagonal from the light colour to the dark, clipped to the key's rounded corners; ::after
 * is the key's surface (its own background colour) on top of it, inset by the bevel's width, with rounded corners. Both
 * scale with the zoom.
 *
 * bevel-2, bevel-3, bevel-4: its width in px (bevel alone is 2px). bevel-light-{colour} and bevel-dark-{colour}: its
 * colours (any of the theme's, or bevel-light-[#rrggbb]). bevel-flat-l and bevel-flat-t: no edge on the left or the
 * top, as a tab has on the side that meets its panel. Not for a select or an input, which have no ::before. A child with
 * a background covers the bevel, so pad the key as wide as the bevel.
 */
const bevel = plugin(({addUtilities, matchUtilities, theme}) => {
    addUtilities({
        ".bevel": {
            "--bevel-width": "2px",
            "--bevel-light": "transparent",
            "--bevel-dark": "transparent",
            "--bevel-l": "1",
            "--bevel-t": "1",
            // Its own stacking context, so the base and the surface stay behind its children but over its background
            isolation: "isolate",
        },
        // Positioned for the base and the surface, unless it is already (no specificity, so absolute and fixed win)
        ":where(.bevel)": {position: "relative"},
        ".bevel::before, .bevel::after": {
            content: '""',
            position: "absolute",
            "z-index": "-1",
            "border-radius": "inherit",
            "pointer-events": "none",
        },
        ".bevel::before": {
            inset: "0",
            background: "linear-gradient(to bottom right, var(--bevel-light) 50%, var(--bevel-dark) 50%)",
        },
        ".bevel::after": {
            inset:
                "calc(var(--bevel-t) * var(--bevel-width)) var(--bevel-width) var(--bevel-width) calc(var(--bevel-l) * var(--bevel-width))",
            "background-color": "inherit",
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
