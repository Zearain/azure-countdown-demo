# Material 3 docked date and time picker: design

Date: 2026-12-09

## Intent and why

The target field has a calendar icon that calls `showPicker()` on a hidden `<input type="date">` (`Pages/Home.razor`, `wwwroot/js/picker.js`). The browser and OS draw that popup, so it can't be styled. It opens only from the icon and picks a date only. We want the calendar to open from the field itself and to look like Material Design, with a time row so date and time are chosen together.

## Goals / Non-goals / Anti-goals

**Goals**
- Clicking or focusing the field (or the icon) opens an M3 docked date picker under the field.
- The popup has a month header with previous/next buttons, a weekday row, a day grid, an hours:minutes time row, and Cancel / OK.
- OK commits through the existing `SetTargetAsync`. Cancel discards.

**Non-goals**
- No year-grid view. Years come from typing or the month buttons.
- No new UI library.
- No backend.

**Anti-goals**
- Typing in the field must not break.
- The popup must not cover the chips or tiles in a way that can't be dismissed.
- The picker must not lose the keyboard or screen-reader access the native picker had.

## Constraints

- Blazor WebAssembly standalone, .NET 10.
- No new UI library.
- Styling uses only the `--md-sys-*` tokens in `src/CountdownWidget/wwwroot/css/app.css`.
- Culture comes from `Prefs.Culture` / `Prefs.Texts`, not `CurrentCulture`. The component subscribes to `Prefs.Changed` and unsubscribes on dispose.
- Values are stored in UTC and shown in local time.
- `js/picker.js` is not fingerprinted, so it must not be cached long-term. The nginx cache rules stay as they are.

## Approaches

- **Own Blazor component (chosen).** `Components/DatePickerPopup.razor` with its own styling on the existing tokens. It fits the no-new-library constraint and the existing culture and theme handling.
- **MudBlazor (rejected).** A new UI library, which this app avoids. The plan records the decision to build our own and gives no further reason.
- **@material/web (rejected).** Same: it adds an external dependency. The plan records the decision and gives no further reason.

## Decisions

**Made by the user**
- A docked popup under the field, opened by click or focus on the field, with typing still working.
- Build our own Blazor component rather than use MudBlazor or Material Web.

**My calls, open to correction**
- A tiny JS helper (`window.pickerDismiss` in `wwwroot/js/picker.js`) closes the popup on an outside click and stops arrow/PageUp/PageDown from scrolling the page while the grid has focus; Escape is handled in Blazor. Blazor keeps the open/closed state. (The Popover API was considered and dropped: the popup is a plain absolutely positioned element.)
- Calendar text from `Prefs.Culture`: month name (`MMMM yyyy`), abbreviated day names, and the first day of the week from `DateTimeFormat.FirstDayOfWeek`. That gives Monday for nb, sv, pl and en-GB.
- 24-hour time, because all supported cultures use it. The default is 09:00, or the current target's time.
- Today gets an outlined circle and the selected day a filled `primary` circle. The grid uses `role="grid"` with arrow, PageUp/PageDown and Enter keys, and `aria-selected` / `aria-current="date"`.
- Typing a valid date in the field moves the popup's view and selection to that date.

## What's left to the implementer

Work items, in order:

- Domain (`Services/TargetInput.cs`): replace `TryWithDate` with `TryCombine(DateOnly, TimeOnly, out DateTimeOffset)`, add `DefaultTimeFor` and a pure `MonthGrid` helper (42 cells). Tests first.
- Texts (`Services/Texts.cs`): `Cancel`, `Ok`, `PreviousMonth`, `NextMonth`, `Hour`, `Minute`, `Time` for en, nb, sv, pl.
- Component: `DatePickerPopup.razor` (+ `.razor.css`) with parameters `Open`, `Value`, `OnConfirm`, `OnClose`, and bUnit tests first.
- Wire into `Home`: remove the hidden date input and `showDatePicker`, add `aria-haspopup` / `aria-expanded`, reduce `picker.js` to the dismiss helper, update `HomeTests`.
- Behaviour tests (Playwright): open on click, pick day and time then OK, Escape and outside click close, typing still works.
- Update the "Culture and input" paragraph in `CLAUDE.md`.

Tasks 2 and 3 can run in parallel. Task 4 needs both. Tasks 5, 6, 7 follow in order. Verification: `dotnet build`, full `dotnet test`, a manual check in light/dark and nb/sv/pl/en, and `docker build`.
