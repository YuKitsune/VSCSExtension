// The microphone's level (0 to 1), which the extension sends many times a second while a meter shows it. Kept out of
// the store, so that nothing but the meter renders for it.

type Listener = (level: number) => void;

const listeners = new Set<Listener>();

export function onInputLevel(listener: Listener) {
    listeners.add(listener);
    return () => void listeners.delete(listener);
}

export function emitInputLevel(level: number) {
    for (const listener of listeners) listener(level);
}
