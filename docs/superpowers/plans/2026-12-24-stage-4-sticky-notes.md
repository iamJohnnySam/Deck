# Sticky Notes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Notes that float on the desktop: plain notes, checklists and reminders, saved safely and shared between PCs.

**Architecture:** `Deck.Core/Notes` holds the note, its store, reminder dates and placement, with no windows. `Deck.App/Notes` holds the note window, the panel, the reminder card and `NotesApp`, which connects them. Each note is one file under `notes/`. Where a note sits on screen is kept on this PC only, so moving one never causes a conflict.

**Tech Stack:** C# / .NET 10, WPF (`RichTextBox`, `WindowChrome`), CommunityToolkit.Mvvm.

**Spec:** `docs/superpowers/specs/2026-12-23-deck-design.md`, "Sticky notes"

## Global Constraints

- A note is never lost because a folder was offline or two PCs changed it.
- Closing hides. Deleting moves to a bin, for 30 days by default.
- Colour, font, text size, days in the bin and the reminder choices are settings.
- Opening Deck, or a reminder, never takes keyboard focus.
- No third-party names, logos or artwork.

## Review Focus

1. A sync brings a new version while the user is typing in that note.
2. A save lands while the sync is replacing the same file.
3. A note written by a newer Deck: leave it alone, never call it damaged.
4. Reminders: monthly on the 31st, missed while off, clock changes, done on another PC.
5. A note whose monitor is gone; exit, crash or a full disk while typing.

### Task 1: Core (`Deck.Core/Notes`)

- `Note`, `TextLine(List<TextPart> Parts, int Bullet)`, `TextPart(Text, Bold, Italic, Underline, Strike)`, `CheckItem(Text, IsDone)`.
- `NoteStore(JsonFileStore, SaveFolderSync, string dataRoot, TimeProvider)`: `Create`, `Update`, `Flush`, `Bin`, `Restore`, `DeleteForever`, `Purge`, `Reload(files)`, `Adopt(conflictCopies)`, `Search`.
- `Reminders`: `Set`, `IsDue`, `Done`, `Snooze`. `NotePlacement.Fit`. `NoteColours`.
- `SaveFolderSync` replaces or deletes a local file only under the same lock as `JsonFileStore.Save`.

### Task 2: Note window. ### Task 3: Panel, reminder card, settings, start-up and exit. ### Task 4: Check on screen, docs, independent review, one fix pass, merge.
