import {useEffect, useState} from "react";
import {useVscsStore} from "../../lib/store.ts";
import {transport} from "../../lib/transport.ts";
import type {RemoteAccessInfo} from "../../lib/types.ts";
import Button from "../Button.tsx";
import QrCode from "../QrCode.tsx";
import SectionHeading from "./SectionHeading.tsx";

// The Remote Control tab, on this computer only: a checkbox that lets other devices connect and, while it is on, the
// QR code that opens the VSCS on one, with a key to copy its address. With more than one network, a key for each.
function RemoteControlSettings() {
    // In the store, which turning it on or off from any UI on this computer updates
    const info = useVscsStore(state => state.remoteAccess);
    const setInfo = (remoteAccess: RemoteAccessInfo) => useVscsStore.setState({remoteAccess});
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | undefined>();

    // Asked once the UI is linked to the extension (again, if the link drops while open)
    const linked = useVscsStore(state => state.linked);
    useEffect(() => {
        if (!linked) return;
        setError(undefined);
        transport
            .invoke<RemoteAccessInfo>("remote_access_get")
            .then(setInfo)
            .catch((e: unknown) => setError(message(e)));
    }, [linked]);

    const setAllowed = async (allowed: boolean) => {
        setBusy(true);
        setError(undefined);
        try {
            setInfo(
                await transport.invoke<RemoteAccessInfo>(allowed ? "remote_access_enable" : "remote_access_disable"),
            );
        } catch (e) {
            setError(message(e));
        } finally {
            setBusy(false);
        }
    };

    const enabled = info?.enabled === true;

    return (
        <div className="h-full w-full flex flex-row">
            <div className="h-full w-80 shrink-0 border-r-2 border-zinc-200 flex flex-col">
                <SectionHeading>Other devices</SectionHeading>
                <div className="px-3 py-3 flex flex-col gap-3">
                    <p className="text-sm">
                        Use the VSCS from a tablet or another computer on the same network. Turning this off disconnects
                        them, and their QR code stops working.
                    </p>
                    <label className="flex flex-row items-center gap-2 font-semibold">
                        <input
                            type="checkbox"
                            className="w-6 h-6 accent-blue-700"
                            checked={enabled}
                            disabled={info === undefined || busy}
                            onChange={e => void setAllowed(e.target.checked)}
                        />
                        Allow remote control from another device.
                    </label>
                    {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}
                </div>
            </div>
            {enabled && (
                <div className="h-full grow min-w-0 flex flex-col">
                    <SectionHeading>Connect a device</SectionHeading>
                    <ConnectDevice urls={info.urls} />
                </div>
            )}
        </div>
    );
}

function ConnectDevice({urls}: {urls: string[]}) {
    const [selected, setSelected] = useState(0);
    const [copied, setCopied] = useState(false);
    const [error, setError] = useState<string | undefined>();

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

    if (url === undefined) return <p className="px-3 py-3">This computer is not on a network.</p>;

    return (
        <div className="grow min-h-0 px-3 py-2 flex flex-row gap-4 overflow-auto">
            <QrCode value={url} className="shrink-0 w-56 h-56" />
            <div className="min-w-0 flex flex-col gap-3">
                <ol className="list-decimal pl-5 text-sm">
                    <li>Connect the device to the same network as this computer.</li>
                    <li>Scan the code with its camera, or open the copied URL in its browser.</li>
                </ol>
                {urls.length > 1 && (
                    <div className="flex flex-row flex-wrap gap-1">
                        {urls.map((u, i) => (
                            <Button
                                key={u}
                                color={u === url ? "selected" : "cyan"}
                                className="h-8 w-auto px-2 text-sm"
                                onClick={() => setSelected(i)}
                            >
                                {new URL(u).hostname}
                            </Button>
                        ))}
                    </div>
                )}
                <Button color={copied ? "green" : "gray"} className="h-12 w-32" onClick={() => void copy()}>
                    {copied ? "Copied" : "Copy URL"}
                </Button>
                {error !== undefined && <p className="text-red-700 font-semibold">{error}</p>}
            </div>
        </div>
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

export default RemoteControlSettings;
