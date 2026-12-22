import type {AlertSettings, BlockedState} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type AlertsState = {
    /** Who blocked the controller, and where (the SAY AGAIN key shows BLOCKED, and the frequencies flash red). */
    blocked: BlockedState;
    alertSettings: AlertSettings | undefined;
};

export const alertsUnlinked: AlertsState = {
    blocked: {transmission: null, frequencies: []},
    alertSettings: undefined,
};

export const alertsEvents: EventHandlers<AlertsState> = {
    "alerts:blocked": payload => ({blocked: payload as BlockedState}),
    "alerts:settings": payload => ({alertSettings: payload as AlertSettings}),
};
