import {createPortal} from "react-dom";
import {useEffect, useState} from "react";
import {transport} from "../lib/transport.ts";
import type {RemoteAccessInfo} from "../lib/types.ts";
import Button from "./Button.tsx";
import QrCode from "./QrCode.tsx";

// Shows a QR code that opens the VSCS on another device (a tablet, say), after turning on access from the network.
function RemoteAccessDialog(props: {onClose: () => void}) {
    const [info, setInfo] = useState<RemoteAccessInfo | undefined>();
    const [selected, setSelected] = useState(0);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | undefined>();

    useEffect(() => {
        transport
            .invoke<RemoteAccessInfo>("remote_access_get")
            .then(setInfo)
            .catch((e: unknown) => setError(message(e)));
    }, []);

    const enable = async () => {
        setBusy(true);
        setError(undefined);
        try {
            setInfo(await transport.invoke<RemoteAccessInfo>("remote_access_enable"));
            setSelected(0);
        } catch (e) {
            setError(message(e));
        } finally {
            setBusy(false);
        }
    };

    const url = info?.urls[selected];

    // In the page body, so no panel's stacking can put anything over it
    return createPortal(
        <div
            data-no-drag
            className="fixed inset-0 z-50 flex items-center justify-center bg-black/40"
            onClick={props.onClose}
        >
            <div
                className="w-[30rem] max-w-[95vw] max-h-[95vh] overflow-hidden flex flex-col gap-3 p-4 bg-gray-300 border-2 border-gray-700 rounded-md"
                onClick={e => e.stopPropagation()}
            >
                <p className="text-lg font-bold">Open on another device</p>

                {info === undefined && error === undefined && <p>Loading...</p>}

                {info !== undefined && !info.enabled && (
                    <>
                        <p>
                            To open the VSCS on a tablet or another computer, allow it on your network first. If Windows
                            asks whether vatSys may use the network, allow it.
                        </p>
                        <Button
                            color="cyan"
                            className="h-14 w-full text-lg"
                            onClick={() => void enable()}
                            disabled={busy}
                        >
                            {busy ? "Allowing..." : "Allow on my network"}
                        </Button>
                    </>
                )}

                {info?.enabled && url === undefined && (
                    <p>This computer is not connected to a network. Connect it, then open this again.</p>
                )}

                {url !== undefined && (
                    <>
                        <p>Scan the code with the device's camera. It must be on the same network as this computer.</p>
                        <p className="text-sm">
                            On an iPad, tap Share, then Add to Home Screen, to open the VSCS like an app, filling the
                            screen without Safari's bars.
                        </p>
                        <QrCode value={url} className="self-center w-64 h-64" />
                        <p className="text-sm break-all select-all bg-white px-1 rounded-sm" title="The address">
                            {url}
                        </p>
                        {info!.urls.length > 1 && (
                            <div className="flex flex-col gap-1">
                                <p className="text-sm">
                                    This computer has more than one network. If the device cannot connect, try another:
                                </p>
                                <div className="flex flex-row flex-wrap gap-1">
                                    {info!.urls.map((u, i) => (
                                        <Button
                                            key={u}
                                            color={i === selected ? "blue" : "cyan"}
                                            className="h-8 w-auto px-2 text-sm"
                                            onClick={() => setSelected(i)}
                                        >
                                            {new URL(u).hostname}
                                        </Button>
                                    ))}
                                </div>
                            </div>
                        )}
                        <p className="text-sm">
                            Anyone with this code can control your VSCS. Delete AccessKey from VSCSExtension.json to
                            make a new code, which shuts out every device that has the old one.
                        </p>
                    </>
                )}

                {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}

                <Button color="gray" className="h-10 w-full" onClick={props.onClose}>
                    Close
                </Button>
            </div>
        </div>,
        document.body,
    );
}

const message = (e: unknown) => (e instanceof Error ? e.message : String(e));

export default RemoteAccessDialog;
