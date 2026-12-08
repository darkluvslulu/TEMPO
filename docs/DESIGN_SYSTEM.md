# Design System

Light only, soft lavender, frosted glass, spacious, generous radii, restrained motion. Gradients are limited to an extremely subtle window backdrop; depth comes from translucent layers, hairlines and soft shadows.

Files (`src/Tempo.Desktop/Styles/`): `Tempo.axaml` (tokens + typography classes), `Glass.axaml` (glass surfaces, buttons, list/segmented controls), `Calendar.axaml` (day cells and day badges shared by Day/Week/Month/Year). Always reference tokens via `DynamicResource`; the app pins the Light theme variant.

Tokens: lavender `AccentBrush`/`AccentSoftBrush`/`AccentTintBrush` for tints; stronger purple `ActionBrush`/`ActionHoverBrush` reserved for selected states and primary actions; text `PrimaryTextBrush`/`SecondaryTextBrush`/`TertiaryTextBrush`; glass `GlassBrush`/`GlassStrongBrush`/`GlassSubtleBrush`/`GlassBorderBrush`; calendar `HairlineBrush`/`WeekendTintBrush`/`TodayTintBrush`/`NowLineBrush`; radii `RadiusSm/Md/Lg/Pill`; shadows `ShadowSoft/ShadowFloat`; type sizes `FontSizeCaption/Body/Heading/Display`.

Components: `Border.glass` (+ `.strong`, `.pill`), `Button.glass-button` (+ `.primary`, `.icon`), `ListBox.glass-list` (+ `.segmented`), `Border.day-cell` (+ `.weekend`, `.today`, `.outside`), `Border.day-badge` (+ `.today`). New calendar views should reuse these rather than add styling.

Typography: Inter (Avalonia.Fonts.Inter); classes `display`, `title`, `subtitle`, `caption`. Motion: 150–180 ms brush transitions on hover/selection only.


Events: muted per-calendar colours in `EventPalette` (lilac, sage, rose, sky, apricot, slate); event chips and blocks use the shared event styles in `Calendar.axaml`. Sample events (`Sample/SampleEventSource.cs`) are visual-development data only.

Forms and popovers (`Forms.axaml`): `Border.popover` (+ `.open` to show; fades and rises in ~250 ms) over `Border.scrim`, `TextBox.field` / `ComboBox.field` / `CalendarDatePicker.field` (soft inset glass fields), `TextBox.title-input`, `TextBox.multiline`, `ToggleSwitch.field`, `TextBlock.field-label`, `TextBlock.error`, `Border.divider`. Tokens added: `GlassPopoverBrush`, `FieldBrush`, `ScrimBrush`, `ErrorBrush`, `ShadowPopover`, plus `*Color` twins for brushes that control themes override. The new-event popover (`Views/EventEditorView`) keeps its title and actions pinned and scrolls the fields on short windows. Events it creates live in `State/InMemoryEventStore` for the running session only (no persistence or sync). Shortcuts: Ctrl+N opens, Esc cancels, Ctrl+Enter saves.

Icons (Styles/Icons.axaml, Views/Icon.cs): one outline set on a 24-unit grid, round caps and joins, 1.7 stroke, no icon-font or package dependency. Use <views:Icon Kind="Plus" Size="18" />; the glyph resolves the Icon{Kind} geometry and takes its colour from the inherited foreground, so hover and selected states recolour it automatically. Add a glyph by defining one StreamGeometry in Icons.axaml. Icon-only buttons use Button.glass-button.icon and must set both ToolTip.Tip and AutomationProperties.Name.

Motion (Styles/Motion.axaml, Views/Motion.cs): CubicEaseOut throughout; press 0.09s, hover/focus 0.15-0.18s, enter/exit 0.22-0.26s. Only opacity, colour and transforms animate (no layout). Calendar pages fade and rise 8px on navigation (page-enter/in classes), glass buttons squeeze to 0.97 when pressed, the sidebar shows a purple 
av-indicator pill on the selected item, and fields ease their focus fill. When Windows 'Show animations' is off, Motion.Reduced adds 
educe-motion to the window, which clears every transition and skips the page fade.

# Keyboard shortcuts

All shortcuts live in ViewModels/Shortcuts.cs (Shortcuts.All, Tips for tooltips). MainWindow forwards key presses to ShortcutDispatcher with a context (text input / focused button). While an overlay is open only Esc (and Enter on the confirm dialog) is handled. Bare keys are ignored in text inputs. Sample events are read-only; Delete and Enter apply to user-created events. The reference is shown in Settings (Ctrl+,).

## Drag and drop

- Pointer delta is snapped to the Settings interval (5/10/15/30/60 min, default 15), so there is no jump at drag start.
- A press becomes a drag only after 4px of movement; plain clicks still select.
- Esc cancels; nothing is written until drop. Resize handles exist on timed events in Day/Week.
- Moving a sample event saves an editable in-memory copy and hides the original.

## Event editing

- Click selects; double-click or Enter opens the editor; right-click opens a glass context menu (Edit, Duplicate, Delete, colour swatches, calendar list). Ctrl+D duplicates.
- Delete always asks for confirmation. Colour is per event (null follows the calendar); changing calendar resets it.
- Sample events become editable in-memory copies on first change, and deleting one hides it.
- All actions go through `IEventActions` so Month, Week and Day behave identically.

## Search

Ctrl+F or the toolbar opens a frosted-glass overlay. Multi-term, case-insensitive AND matching across title, location and notes over the in-memory events only (samples within +/-1 year of the viewed date, user events at any date). Matches are highlighted by `HighlightedText`; titles rank first. Esc closes; the clear button resets the query. Selecting a result navigates to its date.

## Agenda view

Ctrl+5 shows 30 consecutive dates from the viewed date (Previous/Next page by 30 days). Each date has a rail (weekday, date, Today pill; click opens Day view) and a glass group of events: all-day first, then by time, with colour bar, location and time or an All day tag. Empty days read 'No events'. Rows reuse the event gestures (click selects, double-click or Enter opens details, right-click menu); dragging is disabled.

## Year view and responsive layout

- **Year**: twelve `year-card` glass cards built by `YearCalendar.Build` (reuses `CalendarMath.MonthCells`). Day buttons reuse `mini-day` with the `year` size modifier; today is filled with `ActionBrush`, the current month card gets an `ActionBrush` outline, and event days show a dot. A month title opens Month view; a day opens Day view.
- **Responsive**: `MainWindow` sets `compact` (< 1180 wide) and `short` (< 700 high) classes. Compact collapses the New event label, tightens the view tabs, narrows the sidebar to 208 and switches `CalendarMath.Title` to short forms. Short hides the sidebar mini-calendar so navigation stays reachable. Minimum window size is 1000x600.
- **Date pickers**: `CalendarDatePicker.field` replaces Fluent's pictogram button with the TEMPO `Day` icon.

## Text contrast

The muted text tokens were raised to meet WCAG AA (4.5:1) at caption sizes on every surface they appear on.
Ratios below are measured against the composited background and asserted by `tests/Tempo.Desktop.Tests/ContrastTests.cs`,
which parses the real brush definitions rather than a copy of them.

| Token | Hex | On surface | On today tint | On popover |
|---|---|---|---|---|
| `PrimaryTextBrush` | `#1E1B2E` | 15.53 | 14.10 | 15.85 |
| `SecondaryTextBrush` | `#605D74` | 5.86 | 5.31 | 5.97 |
| `TertiaryTextBrush` | `#6A667E` | 5.09 | 4.62 | 5.19 |

White text on `ActionBrush` (`#6D4DDB`) is 5.62:1 and is safe. White on the lighter lavender `#8B7FE8` is
only 3.33:1, so that colour is a fill or a border, never a background for small white text. `AccentDeepBrush`
(`#6A5BD6`) is 4.76:1 and usable for text on light surfaces.

The brief's suggested brush `#7A7790` measured 3.99:1 on the surface and 3.62:1 on the today tint, so it was
rejected for secondary text; `#605D74` and `#6A667E` keep the same muted-hue character while clearing AA.
