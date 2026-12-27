# Manual checks

Checks that need a real screen, mouse or sign-in. Run them against a Release build before each release, and record the date and result.

| Check | Result |
|---|---|
| Opens on both outer edges and on an edge shared by two monitors | Not yet checked |
| Does not open when the pointer crosses between monitors | Not yet checked |
| A maximised browser's scrollbar drags normally, with Side set to right and to left | Not yet checked |
| Typing in another program continues when the toolbar opens by mouse | Not yet checked |
| Full-screen video blocks the mouse; Ctrl+Alt+D still works | Not yet checked |
| Placement at 100% and 150% scaling on different monitors | Not yet checked (100% on one monitor passes) |
| Right-click menu on an app and on a pin, by mouse and by Shift+F10 | Not yet checked |
| Right-clicking an empty part of the toolbar offers to pin an item | Not yet checked by mouse (passes by keyboard) |
| Pins can be dragged in and reordered | Not yet checked |
| Save folder unavailable at start, then available | Not yet checked |
| Starts after signing in to Windows | Not yet checked |
| Strip, menus and settings can be used by keyboard alone | Not yet checked |
| Actions from an added app's right-click menu | Not yet checked |
| Typing, Tab and a screen reader inside a panel app | Not yet checked |
| Auto clicker clicks at the pointer and at a fixed point, and Ctrl+Alt+S stops it at 10 ms | Not yet checked |
| Auto clicker set to pause does so while the mouse moves, at the pointer and at a fixed point, and carries on after | Not yet checked |
| Mouse mover moves and returns, and lets go when the mouse is taken | Not yet checked |
| Updating from 0.9.2 keeps the clicker and the mover, with their settings, and whether each was on, hidden and where it was | Not yet checked |
| A removed module stays removed after restarting Deck | Not yet checked |
| Auto clicker holds back over Deck and over a program running as administrator | Not yet checked |
| Both stop on lock and sleep, and the mover returns after unlocking when set to | Not yet checked |
| Typing, formatting, bullets, paste and undo in a note by keyboard | Not yet checked |
| Dragging, resizing and colouring a note, and dragging checklist lines | Not yet checked |
| Notes return to the right place at 100% and 150% scaling and after unplugging a monitor | Not yet checked |
| A reminder's card and notification appear while typing elsewhere, without taking focus, and wait during full screen | Not yet checked |
| Adding a real issue with a pasted token, and with the GitHub CLI login | Not yet checked |
| Clicking an issue opens it in the browser | Not yet checked |
| A GitHub note lists a public repository, and explains a missing one and a missing sign-in | Passed 2026-12-24 |
| Notes survive signing out and restarting Windows | Not yet checked |
| Notes, panel and reminder card draw correctly, light and dark | Passed 2026-12-24 |
| Edits survive Deck being ended by force after 2 seconds | Passed 2026-12-24 |
| Neither tool starts while another program holds the stop shortcut | Passed 2026-12-24 |
| Add, update and remove both samples from Settings | Passed 2026-12-24 |
| A panel app cannot reach anything it did not ask for | Passed 2026-12-24 with a test app that tries |
| Every theme draws correctly on the bar | Passed 2026-12-24 |
| Settings pages, app settings and the pin panel draw correctly, light and dark | Passed 2026-12-24 |
| Settings, pin settings and app settings open from their buttons | Passed 2026-12-24 |
| Idle CPU averages under 1% of one core | Passed 2026-12-24: 0 to 1.2% over 4-second samples |
| Memory recorded | 2026-12-24: 116 MB private, 197 MB working set, after opening Settings |
| The setup program installs without administrator rights, with a start-menu entry | Passed 2026-12-24 |
| An update is put in place by the button, at Exit, and at the next start | Passed 2026-12-24. For Exit, a test build took the same path without the tray menu |
| An update that failed once is not tried at every start | Passed 2026-12-24 |
| A download that is cut off leaves a working Deck | Passed 2026-12-24 |
| Removing Deck while it runs keeps the user's data, and another copy's start-up entry | Passed 2026-12-24 |
| Browser sign-in: code, waiting, signed in, refused, sign in again | Passed 2026-12-24 against a stand-in for GitHub. Not yet with a real GitHub App |
| Right-click an empty part of the bar with a real mouse | Not checked yet |
| Update from one published release to the next | Passed 2026-12-25, from 0.9.0 to 0.9.1 |
| After a colour theme change, open or closed, the bar's buttons are still there for a screen reader | Passed 2026-12-25 through UI Automation, not with a real screen reader |
| The first opening of a panel app shows no black box | Passed 2026-12-25, three times |
| A pin whose folder appears after Deck started gets its icon | Passed 2026-12-25 |
| The bar and its panel draw correctly on the right, left, top and bottom | Passed 2026-12-25 on one monitor |
| Panels grow out of their icon and shrink back into it, also after quick changes of mind | Passed 2026-12-25 |
| Right-click menus on the bar are readable and open beside it | Passed 2026-12-25 by keyboard, on the right |
| Glass and islands under a Windows high contrast theme | Not yet checked |
| Icons lift under a real mouse, and pins can be dragged along a level bar | Not yet checked |
| The Wallpaper theme follows a change of desktop picture | Not yet checked |
| The pill draws correctly small, open and tucked, in gradient, patterned and plain themes | Passed 2026-12-26, drawn from its own window |
| The pill opens under a real mouse, its buttons work, and it closes when the mouse leaves | Not yet checked |
| The pill shows music with its cover, and the volume as it changes | Not yet checked |
| The pill keeps away during full screen, except for running tools | Not yet checked |
| The timer sounds at the end | Not yet checked |
| Clock, weather and system show on the bar, and their panels and the clipboard panel draw correctly | Passed 2026-12-26 on the left, with real forecasts |
| Copying in another program adds to the clipboard history, and a password manager's copy does not | Not yet checked |
