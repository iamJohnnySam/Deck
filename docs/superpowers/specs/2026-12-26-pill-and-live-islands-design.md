# The pill and live islands: design and build order

Status: asked for in conversation. Date: 2026-12-26. Follows 2026-12-25-islands-design.md.

## Intent

Deck should tell what is going on without being opened. The pill shows what is happening now. Live islands on the bar show things worth a glance.

## The pill

A glass capsule at the top middle of the main monitor, or the bottom middle. It is not there when there is nothing to show.

| Shows | Until | Controls when open |
|---|---|---|
| Reminders that are due | Answered | Done, snooze, tomorrow, open |
| A finished timer | Dismissed | Dismiss, 5 more minutes |
| A change of volume | A moment later | None |
| A running tool | It stops | Stop |
| A running timer | It ends | Pause, stop |
| Music from any player | Half a minute after pausing | Previous, play or pause, next |

Rules:

- Small shows the most important one, with an icon for each other. Resting the pointer on it opens it with all of them.
- Reminders and finished timers open it by themselves.
- Music tucks away to a thin line a few seconds after the last news, so that it does not cover tabs and titles. This is a setting.
- It never takes the keyboard. Everything it offers can also be done from the bar.
- Over a full-screen window only running tools show, because those must stay visible.
- When the bar is on the pill's edge, the pill goes to the opposite one.
- Turned off, reminders and running tools go back to their own corner cards.
- Music and volume come from Windows. Nothing is saved or sent.

## Timer

A tool on the bar: a length, presets, start, pause and reset, with a sound at the end that can be turned off. It is not kept when Deck closes.

## Live islands

Clock, weather, system, calendar and clipboard are ordinary Deck tools, so each can be turned off, hidden, ordered and given settings. The clock, weather and system show their value on the bar in place of an icon, on an island of their own.

- Clock and calendar: the time on the bar, a month to look through in the panel.
- Weather: needs a place name, and asks nothing of the internet until it has one. Forecasts are from Open-Meteo, which needs no account.
- System: processor and memory in use, with the last minute as a line in the panel.
- Clipboard: the last texts copied. It starts only when turned on in its panel, stays in memory, is lost when Deck closes, and skips what password managers mark as private.

## Build order

1. The pill's rules and the countdown (Core).
2. Timer, music and volume (App).
3. The pill's window and settings (App).
4. Live items on the bar (Core and App).
5. Clock and calendar, system, weather, clipboard.
6. README, pictures, screen checks.
