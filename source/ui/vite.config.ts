import {defineConfig} from "vite";
import react from "@vitejs/plugin-react";

// The UI runs in the Chromium that vatSys ships (CefSharp 94), so the build must target Chrome 94.
// For the same reason the UI uses Tailwind CSS 3: Tailwind 4 needs Chrome 111 or later.
export default defineConfig({
    plugins: [react()],
    build: {
        target: "chrome94",
        cssTarget: "chrome94",
        outDir: "dist",
        emptyOutDir: true,
    },
    server: {
        // `npm run dev` serves the UI with hot reload, and sends the WebSocket to the extension in vatSys
        port: 5173,
        proxy: {
            "/ws": {target: "ws://localhost:9610", ws: true},
        },
    },
});
