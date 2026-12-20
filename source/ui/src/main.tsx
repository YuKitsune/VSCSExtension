import {createRoot} from "react-dom/client";
import App from "./App.tsx";
import "./styles.css";

// No context menus anywhere, from a right-click or a long press: the VSCS is a panel of keys, not a web page
window.addEventListener("contextmenu", event => event.preventDefault(), {capture: true});

createRoot(document.getElementById("root")!).render(<App />);
