import type {RecordedCall} from "./types.ts";

const megahertz = (hz: number) => (hz / 1_000_000).toFixed(3);

/**
 * Who was on a frequency call, each with their frequencies together: "118.500 + 124.200  ELW" for the controller
 * transmitting on two, "118.500  QFA1, VOZ2" for two stations on one, or just "118.500" when nobody is known.
 */
export function frequencyText(call: RecordedCall): string {
    // Each name (the position ID, else the callsign) with its frequencies, in order
    const byName = new Map<string, number[]>();
    for (const p of call.participants) {
        if (p.kind !== "frequency") continue;
        const name = p.positionId ?? p.callsign ?? "";
        const frequencies = byName.get(name) ?? [];
        if (!frequencies.includes(p.frequencyHz)) frequencies.push(p.frequencyHz);
        byName.set(name, frequencies);
    }

    // Names on the same frequencies share an entry
    const groups = new Map<string, string[]>();
    for (const [name, frequencies] of byName) {
        const key = frequencies.map(megahertz).join(" + ");
        groups.set(key, [...(groups.get(key) ?? []), ...(name === "" ? [] : [name])]);
    }

    return [...groups]
        .map(([frequencies, names]) => (names.length === 0 ? frequencies : `${frequencies}  ${names.join(", ")}`))
        .join("; ");
}

/** The frequencies a call was on: "118.500 + 124.200". */
export function frequencies(call: RecordedCall): string {
    const hz = call.participants.flatMap(p => (p.kind === "frequency" ? [p.frequencyHz] : []));
    return [...new Set(hz)].map(megahertz).join(" + ");
}

/** The positions on a line call. */
export const positions = (call: RecordedCall) =>
    call.participants.flatMap(p => (p.kind === "call" ? [p.positionId] : []));

/** The callsigns heard on a frequency call. */
export const callsigns = (call: RecordedCall) =>
    call.participants.flatMap(p => (p.kind === "frequency" && p.callsign !== null ? [p.callsign] : []));
