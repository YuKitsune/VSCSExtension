---
paths:
  - "source/VSCSExtension/**"
---

# The extension and its vatSys adapters

`source/VSCSExtension` runs inside vatSys. The extension host starts it, and can stop and reload it while vatSys keeps
running. **After a stop, vatSys must behave exactly as if the extension had never been loaded.** A reload must not
leave two copies of anything.

## Every change to vatSys is undone on stop

Anything the extension does to vatSys or the machine is paired with its undo, written in the same change:

| Does | Undoes |
|---|---|
| Subscribes to a vatSys event (`+=`) | Unsubscribes (`-=`) the same handler instance |
| Attaches to an audio object (AFV/Mumble) | Detaches; use `Attachment<T>`, which follows vatSys replacing the object |
| Adds controls, rows or menu items to a vatSys window | Removes them and restores the layout (`KeybindInjector`) |
| Hides or changes a vatSys window | Restores it as it was before the first change (`BuiltInVscsWindow.Restore`) |
| Sets a vatSys field, property or setting | Records the original value first, puts it back |
| Starts a timer, thread, listener, poller | Stops it and waits for it to finish |
| Changes Windows state (app volume, media playback) | Restores the original state |

How to wire the undo, in order of preference:

1. The type is a singleton that implements `IDisposable` and undoes in `Dispose`. The container disposes singletons in
   reverse order of creation after `StopAsync`. Modules started with `AddModule<T>()` + `IStartable` start in `Start()`
   and undo in `Dispose()`.
2. Something `Extension.StartAsync` does directly pushes its undo onto `_stopActions`.

Rules:

- Capture the original state **before** the first change, not at stop time (by then it is your own state).
- Undo is idempotent and safe if start failed halfway: `Dispose` twice, or after a failed `Start`, does no harm.
- Undo never throws into vatSys: catch, log, and continue undoing the rest.
- Undo runs on vatSys's UI thread when it touches UI or audio (`VatSysThread.Run`).
- Don't leave static state behind. A reloaded build is a new assembly; anything static in the old one leaks.
- A change that adds a modification to vatSys without its undo is incomplete. When you review or finish a change here,
  list what it changes in vatSys and where each is undone.

## Talking to vatSys

- Only `VatSys/` uses vatSys's types (enforced by `ArchitectureTests`); only `VatSys/Attachments` (and `VatSysBridge`)
  use AFV and Mumble. Everything else goes through the Core ports (`IRadioProvider`, `ICoordinationProvider`, ...).
- Use vatSys's public API first. Reflection into non-public members is a last resort: keep it in one adapter, look the
  member up once, and if it is missing (a vatSys update), log once and leave vatSys alone instead of throwing.
- vatSys's audio, lines and windows are used from its UI thread only: `VatSysThread.Run`.
- An adapter translates vatSys into Core's language and publishes bus messages; it holds no feature logic. If you are
  writing a decision in an adapter, it probably belongs in a Core module.
- Never send anything over the VATSIM network.

## C# events here

C# events are fine in WinForms/WPF/CefSharp window code and for vatSys's own events. They don't cross into Core:
an adapter that hears one publishes a bus message.
