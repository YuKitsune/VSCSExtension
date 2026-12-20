import type {Command, EventName, EventPayloads} from "./types.ts";

// The WebSocket to the extension. Modelled on the vacs client's remote transport: request/response for commands,
// pushed events for changes, a ping to notice a dead connection, and a reconnect loop.

const PING_INTERVAL_MS = 5_000;
const PONG_TIMEOUT_MS = 5_000;
const RECONNECT_DELAY_MS = 2_000;

type ServerMessage =
    | {type: "response"; id: string; ok: true; data: unknown}
    | {type: "response"; id: string; ok: false; error: string}
    | {type: "event"; name: EventName; payload: unknown}
    | {type: "pong"};

const ACCESS_KEY_STORAGE_KEY = "vscs-access-key";

// Other devices need the access key, which the QR code's address carries (?key=). It is kept, so the page still
// connects when opened again without it (from the history, or a Home Screen icon). This computer needs none.
function getAccessKey(): string | null {
    const fromUrl = new URLSearchParams(window.location.search).get("key");
    try {
        if (fromUrl !== null) {
            localStorage.setItem(ACCESS_KEY_STORAGE_KEY, fromUrl);
            return fromUrl;
        }
        return localStorage.getItem(ACCESS_KEY_STORAGE_KEY);
    } catch {
        // Storage can be off (private browsing)
        return fromUrl;
    }
}

type Pending = {resolve: (value: unknown) => void; reject: (reason: unknown) => void};

type Handlers = {
    onOpen: () => void;
    onClose: () => void;
    onEvent: <E extends EventName>(name: E, payload: EventPayloads[E]) => void;
};

class Transport {
    private ws: WebSocket | null = null;
    private pending = new Map<string, Pending>();
    private nextId = 0;
    private pingInterval: number | undefined;
    private pongTimeout: number | undefined;
    private handlers: Handlers | undefined;

    start(handlers: Handlers) {
        const started = this.handlers !== undefined;
        this.handlers = handlers;
        if (!started) this.connect();
    }

    private connect() {
        const protocol = window.location.protocol === "https:" ? "wss:" : "ws:";
        const key = getAccessKey();
        const query = key !== null ? `?key=${encodeURIComponent(key)}` : "";
        const ws = new WebSocket(`${protocol}//${window.location.host}/ws${query}`);
        this.ws = ws;

        ws.onopen = () => {
            this.startPing();
            this.handlers?.onOpen();
        };

        ws.onmessage = (event: MessageEvent<string>) => this.handleMessage(JSON.parse(event.data));

        ws.onclose = () => {
            this.stopPing();
            this.ws = null;
            for (const pending of this.pending.values()) pending.reject(new Error("Connection lost"));
            this.pending.clear();
            this.handlers?.onClose();
            window.setTimeout(() => this.connect(), RECONNECT_DELAY_MS);
        };
    }

    private handleMessage(message: ServerMessage) {
        switch (message.type) {
            case "pong":
                window.clearTimeout(this.pongTimeout);
                this.pongTimeout = undefined;
                break;
            case "response": {
                const pending = this.pending.get(message.id);
                if (pending === undefined) break;
                this.pending.delete(message.id);
                if (message.ok) pending.resolve(message.data);
                else pending.reject(new Error(message.error));
                break;
            }
            case "event":
                this.handlers?.onEvent(message.name, message.payload as never);
                break;
        }
    }

    invoke<T = void>(cmd: Command, args?: Record<string, unknown>): Promise<T> {
        const ws = this.ws;
        if (ws === null || ws.readyState !== WebSocket.OPEN) {
            return Promise.reject(new Error("Not connected to vatSys"));
        }

        const id = String(++this.nextId);
        return new Promise<T>((resolve, reject) => {
            this.pending.set(id, {resolve: resolve as (value: unknown) => void, reject});
            ws.send(JSON.stringify({type: "invoke", id, cmd, args: args ?? {}}));
        });
    }

    private startPing() {
        this.stopPing();
        this.pingInterval = window.setInterval(() => {
            if (this.ws?.readyState !== WebSocket.OPEN) return;
            this.ws.send(JSON.stringify({type: "ping"}));
            this.pongTimeout ??= window.setTimeout(() => this.ws?.close(), PONG_TIMEOUT_MS);
        }, PING_INTERVAL_MS);
    }

    private stopPing() {
        window.clearInterval(this.pingInterval);
        window.clearTimeout(this.pongTimeout);
        this.pingInterval = undefined;
        this.pongTimeout = undefined;
    }
}

export const transport = new Transport();
