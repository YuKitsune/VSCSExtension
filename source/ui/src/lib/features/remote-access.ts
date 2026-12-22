import type {RemoteAccessInfo} from "../types.ts";
import type {EventHandlers} from "./feature.ts";

export type RemoteAccessState = {
    /** Access from other devices, once the settings have asked for it. Every UI is told when it changes. */
    remoteAccess: RemoteAccessInfo | undefined;
};

export const remoteAccessUnlinked: RemoteAccessState = {
    remoteAccess: undefined,
};

export const remoteAccessEvents: EventHandlers<RemoteAccessState> = {
    remote_access: payload => ({remoteAccess: payload as RemoteAccessInfo}),
};
