/**
 * How a feature follows the extension's events (by the event's name): each returns the change to the feature's own
 * state, or nothing.
 */
export type EventHandlers<S> = Record<string, (payload: unknown, state: S) => Partial<S> | undefined>;
