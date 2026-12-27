import type {RadioKeyType, UiPreferences} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type UiPreferencesState = {
    /** The UI's own preferences, kept by the extension for every UI, once the state has loaded. */
    uiPreferences: UiPreferences | undefined;
};

export const uiPreferencesUnlinked: UiPreferencesState = {
    uiPreferences: undefined,
};

export const uiPreferencesEvents: EventHandlers<UiPreferencesState> = {
    "ui:preferences": payload => ({uiPreferences: payload as UiPreferences}),
};

/** The radio panel's keys: compact unless the controller chose full. */
export const radioKeyType = (state: UiPreferencesState): RadioKeyType => state.uiPreferences?.radioKeys ?? "compact";
