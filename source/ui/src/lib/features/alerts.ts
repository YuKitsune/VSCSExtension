import type {AlertSettings, BlockedState} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type AlertsState = {
    /** Who blocked the controller, and where, as the extension reports it. Shown through {@link shownBlocked}. */
    blocked: BlockedState;
    alertSettings: AlertSettings | undefined;
};

const NOT_BLOCKED: BlockedState = {transmission: null, frequencies: []};

/**
 * Blocked as the UI shows it (BLOCKED on the SAY AGAIN key, and the frequencies flashing red): nothing while the
 * Display Blocked Alert setting is off.
 */
export const shownBlocked = (state: AlertsState): BlockedState =>
    state.alertSettings?.showBlocked === false ? NOT_BLOCKED : state.blocked;

export const alertsUnlinked: AlertsState = {
    blocked: NOT_BLOCKED,
    alertSettings: undefined,
};

export const alertsEvents: EventHandlers<AlertsState> = {
    "alerts:blocked": payload => ({blocked: payload as BlockedState}),
    "alerts:settings": payload => ({alertSettings: payload as AlertSettings}),
};
