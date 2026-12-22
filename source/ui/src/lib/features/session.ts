import type {SelectedPilot, SessionInfo} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type SessionState = {
    session: SessionInfo;
    /** The pilot selected on the radar, or null. */
    selectedPilot: SelectedPilot | null;
};

export const sessionUnlinked: SessionState = {
    session: {connected: false, callsign: null, canTransmit: false, positionId: null},
    selectedPilot: null,
};

export const sessionEvents: EventHandlers<SessionState> = {
    session: payload => ({session: payload as SessionInfo}),
    "radar:selected_pilot": payload => ({selectedPilot: payload as SelectedPilot | null}),
};
