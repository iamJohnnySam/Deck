# Islands: design and build order

Status: approved in conversation. Date: 2026-12-25.

## Intent

Deck should feel light and alive: small floating groups of glass, icons that answer to the touch, and panels that grow out of the group they belong to. The one solid strip and its flat panel go. Everything Deck does today stays.

## Goals

- The bar is a few rounded islands in the middle of its side: Deck's own buttons, tools and apps, and pins.
- Each island looks like frosted glass over the wallpaper. Themes tint the glass, and a new Wallpaper theme takes its colours from the picture.
- Movement uses springs. A movement that is interrupted turns around from where it is, at the speed it had.
- Icons grow under the pointer, give way when pressed and hop when they open something.
- A panel grows out of its icon, is as tall as it needs to be, and shrinks back into the icon.
- The bar can sit at the top or bottom as well as the left or right. Right stays the default.
- Settings for the glass, for springy or calm movement, and for its speed.

## Not in this step

- Status pill, clock, weather, system load, calendar and clipboard. They come next.
- Replacing the taskbar, Start or Alt+Tab.
- Live blur of the windows behind. Windows gives it to no app while "Transparency effects" is off, and not at all on Windows 10.

## Approaches considered

| Glass made from... | For | Against |
|---|---|---|
| Windows' live blur | Shows what is really behind | Black when transparency effects are off; Windows 11 only; a second window to keep in step |
| **A blurred copy of the wallpaper (chosen)** | Works on every supported Windows and setting; cheap | Does not show the windows behind |
| Colour only | Simplest | Does not look like glass. Kept as a setting |

## Rules

- White icons keep a contrast of at least 4.5 on every theme and wallpaper: the blurred picture is darkened until they do, and mixing it with a theme cannot undo that.
- Clicks between the islands go to the window behind, except inside the bar's own small gaps.
- The space between an island and the screen edge belongs to the island, so an icon can be hit by pushing the pointer to the edge.
- With animations off in Deck or Windows, everything arrives at once.
- Nothing runs while nothing moves.
- In high contrast the glass is off.
- An unreadable wallpaper leaves the plain theme.

## Build order

1. Springs and motion choices (Core).
2. Wallpaper: blur, darken, pick colours (Core); find and load the picture (App).
3. Four sides: edge trigger and panel placement (Core).
4. Glass surface, islands and icon movement (App).
5. Panels that grow (App).
6. Settings, README, pictures, screen checks.
