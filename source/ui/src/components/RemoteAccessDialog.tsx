import {useState} from "react";
import {createPortal} from "react-dom";
import type {RemoteAccessInfo} from "../lib/types.ts";
import Button from "./Button.tsx";
import QrCode from "./QrCode.tsx";

// The QR code that opens the VSCS on another device, with a key to copy its address. With more than one network, a key
// for each.
function RemoteAccessDialog(props: {info: RemoteAccessInfo; onClose: () => void}) {
    const [selected, setSelected] = useState(0);
    const [copied, setCopied] = useState(false);
    const [error, setError] = useState<string | undefined>();

    const urls = props.info.urls;
    const url = urls[Math.min(selected, urls.length - 1)];

    const copy = async () => {
        if (url === undefined) return;
        setError(undefined);
        try {
            await copyText(url);
            setCopied(true);
            setTimeout(() => setCopied(false), 1500);
        } catch (e) {
            setError(message(e));
        }
    };

    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40" onClick={props.onClose}>
            <div
                className="w-[24rem] max-w-[95vw] max-h-[95vh] overflow-hidden flex flex-col gap-3 p-4 bg-gray-300 border-2 border-gray-700 rounded-md"
                onClick={e => e.stopPropagation()}
            >
                <p className="text-lg font-bold">Connect a device</p>

                {url === undefined ? (
                    <p>This computer is not on a network.</p>
                ) : (
                    <>
                        <ol className="list-decimal pl-5 text-sm">
                            <li>Connect the device to the same network as this computer.</li>
                            <li>Scan the code with its camera, or open the copied URL in its browser.</li>
                        </ol>
                        <QrCode value={url} className="self-center w-64 h-64" />
                        {urls.length > 1 && (
                            <div className="flex flex-row flex-wrap gap-1">
                                {urls.map((u, i) => (
                                    <Button
                                        key={u}
                                        color={u === url ? "blue" : "cyan"}
                                        className="h-8 w-auto px-2 text-sm"
                                        onClick={() => setSelected(i)}
                                    >
                                        {new URL(u).hostname}
                                    </Button>
                                ))}
                            </div>
                        )}
                    </>
                )}

                {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}

                <div className="h-12 flex flex-row gap-2">
                    <Button
                        color={copied ? "green" : "gray"}
                        className="h-full flex-1"
                        disabled={url === undefined}
                        onClick={() => void copy()}
                    >
                        {copied ? "Copied" : "Copy URL"}
                    </Button>
                    <Button color="gray" className="h-full flex-1" onClick={props.onClose}>
                        Close
                    </Button>
                </div>
            </div>
        </div>,
        document.body,
    );
}

// The clipboard API where the page may use it, else the older copy command (an embedded browser may lack the API)
async function copyText(text: string) {
    if (navigator.clipboard?.writeText !== undefined) {
        try {
            await navigator.clipboard.writeText(text);
            return;
        } catch {
            // Not allowed here: try the copy command
        }
    }

    const area = document.createElement("textarea");
    area.value = text;
    area.style.position = "fixed";
    area.style.opacity = "0";
    document.body.appendChild(area);
    area.select();
    const copied = document.execCommand("copy");
    area.remove();
    if (!copied) throw new Error("Cannot copy the URL here");
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default RemoteAccessDialog;
