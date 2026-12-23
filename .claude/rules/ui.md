---
paths:
  - "source/ui/**"
---

# The web UI

- The UI owns all UI/UX: keys, presses, holds, toggles, pages, tabs, layout, display text, show/hide. The backend only
  publishes state and accepts single-purpose commands. A toggle is the UI reading state and sending `play` or `pause`;
  never add a toggle or "press" command to the hub to save UI code.
- Talk to the backend only through the hub's commands and the state it pushes; don't invent client-side copies of
  backend logic.
- Bool props and state follow the same naming as C#: `isHeld`, `isTransmitting`, `hasRecordings`, never `held`,
  `txActive`.
- Use the domain words: a line **call** vs a radio **transmission**; PLAY BACK lists **recordings** (shown as "records");
  the pilot text chat is **Radio Messages**.
- TypeScript strict; no `any`, no `@ts-ignore`. `npm run typecheck` and `npm run build` pass before you finish.
- Reuse the components in `src/components` and helpers in `src/lib` before writing new ones.
