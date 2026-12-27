/** @type {import('tailwindcss').Config} */
export default {
    content: ["./index.html", "./src/**/*.{ts,tsx}"],
    theme: {
        extend: {
            // The bevels' widths, kept whole screen pixels at any zoom (lib/borders.ts)
            borderWidth: {
                2: "var(--border-2)",
                3: "var(--border-3)",
                4: "var(--border-4)",
            },
        },
    },
    plugins: [],
};
