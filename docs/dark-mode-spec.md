# Spec: Dark Mode and Theme Support for Servy Desktop and Servy Manager

Status: Draft
Date: 2026-12-17
Scope: `src/Servy`, `src/Servy.Manager`, `src/Servy.UI`

## 1. Problem

Both WPF applications currently use the default light Aero2 theme. In Windows dark
mode the white window backgrounds, data grids, forms, tree view and dialogs are
glaring, especially in Servy Manager's Dashboard, Logs and Dependencies tabs. Only
the Console tab is already dark.

## 2. Goals

1. Servy Desktop and Servy Manager support light and dark themes.
2. By default both applications follow the Windows app theme (`System`).
3. Users can explicitly choose `System`, `Light` or `Dark` from the menu in either
   application, and the choice persists across restarts and is shared by both apps.
4. No white panels, white text boxes, light headers, light hover/selection states or
   light graph surfaces remain in dark mode.
5. Light mode preserves the current appearance and layout closely.
6. Existing localization, UI Automation attributes, keyboard shortcuts and saved
   window/column layout keep working.

## 3. Non-goals

- Custom-drawn WPF templates for every control. The built-in .NET 10 Fluent theme
  is the base; only controls and colors that stay light or break are customized.
- Dark styling of native Windows dialogs (`MessageBox`, `OpenFileDialog`,
  `SaveFileDialog`, WinForms `FolderBrowserDialog`). They follow the Windows app
  theme, not an application override. This is accepted for the first release.
- Per-application theme overrides (Desktop and Manager always share one setting).
- Live theme changes without restarting. Changing the menu setting persists the
  value and restarts the application, matching the existing Language menu behavior.
- CLI, PowerShell module, installer and documentation website changes, beyond
  updating user-facing docs/changelog if requested separately.

## 4. User Experience

### 4.1 Default behavior

- Fresh installations and existing settings files without a `Theme` key use
  `system`.
- With `system`, the effective theme follows Windows "Choose your app mode".
  Windows High Contrast settings take precedence and must not be overridden.
- The application title bar matches the effective theme in dark mode.

### 4.2 Theme menu

Add a `Theme` submenu to the top menu of both applications, immediately after the
existing `Language` menu:

- `System`
- `Light`
- `Dark`

Each item is checkable and reflects the stored setting (one-way binding, like the
language items). Automation properties are required:

- Menu: `AutomationId="ThemeMenu"`
- Items: `ThemeSystemMenuItem`, `ThemeLightMenuItem`, `ThemeDarkMenuItem`
- `AutomationProperties.Name` / `HelpText` from localized resources.

Selecting a different value:

1. Asks for confirmation that the application will restart and unsaved input will
   be lost.
2. If declined, nothing is written and the current check state remains.
3. If confirmed, writes `Theme` to the running application's settings file and to
   the other application's settings file in the same directory, then restarts.
4. If writing fails, shows an error, logs a warning, and keeps the old setting.

### 4.3 Settings

Add `"Theme": "system"` to:

- `src/Servy/appsettings.desktop.json`
- `src/Servy.Manager/appsettings.manager.json`

Accepted values (case-insensitive): `system`, `light`, `dark`. Missing, blank or
unknown values fall back to `system` and log a warning for unknown values.

## 5. Technical Design

### 5.1 Shared theming in `Servy.UI`

Create a shared theming module in `Servy.UI` (namespace `Servy.UI.Theming`):

- `AppTheme` enum: `System`, `Light`, `Dark`.
- `ThemeManager` / `StartupTheme`:
  - `Parse` / `ReadTheme(configPath)` reading the `Theme` key, same JSON/atomic
    write approach as `StartupCulture`.
  - `Apply(Application app, AppTheme theme)` maps to WPF `ThemeMode`
    (`System`/`Light`/`Dark`), called before the splash or main window is created.
  - `WriteThemeToAll(configPath, theme)` mirrors `StartupCulture.WriteLanguageToAll`
    to keep `appsettings.desktop.json` and `appsettings.manager.json` in sync.
- `ThemeSwitcher` mirrors `LanguageSwitcher.ChangeAsync` (confirmation, persist,
  restart through `AppRestarter`).
- If `ThemeMode.System` shows .NET 10 Fluent defects (for example DatePicker or
  DataGrid issues), load `PresentationFramework.Fluent;component/Themes/Fluent.xaml`
  explicitly and track Windows theme changes via `SystemEvents` as the fallback.
  `ThemeMode` is experimental (`WPF0001`); suppress the warning narrowly in the
  projects that use it or use the explicit Fluent resource dictionary.

Both `src/Servy/App.xaml.cs` and `src/Servy.Manager/App.xaml.cs` call
`StartupTheme.Apply` during startup before any window is instantiated.

### 5.2 Shared semantic colors

Add shared light/dark theme resources (in `Servy.UI`, merged by both
`App.xaml` files) rather than duplicating palettes. Use Fluent theme brush keys
where they fit and semantic custom keys for brand/special surfaces:

- `RowHoverBrush`
- `ControlBorderBrush`
- `AccentBrush`, `AccentHoverBrush`, `AccentPressedBrush`
- `AccentFillBrush`, `AccentGridPenBrush`, `AccentBackgroundBrush`
- selection highlight and selected-text colors
- page/card background, primary/secondary text, error text
- dependency status colors (running, cyclic, unavailable)

Rules:

- All theme-sensitive references use `DynamicResource`, not `StaticResource`, so
  system theme changes and resource swaps update every surface.
- Remove hardcoded `White`, `Black`, `Red`, `#...` colors from views, including:
  - `Servy.Manager/App.xaml`
  - `Servy.Manager/Views/DependenciesView.xaml`
  - `Servy.Manager/Views/Controls/ServiceListControl.xaml`
  - `Servy.Manager/Views/Controls/PidBadgeControl.xaml`
  - `Servy.Manager/Views/ConsoleView.xaml` (keep dark console palette, but theme
    its borders, context menu, selection and scrollbars consistently)
  - `Servy.UI/Views/SplashWindow.xaml` (`Background="White"`)
  - `Servy/Views/PasswordPromptWindow.xaml` (`Foreground="Red"`)
- Replace `SystemColors.*BrushKey` usage where it does not provide correct dark
  contrast (DataGrid rows, disabled/secondary text, highlights) with the semantic
  brushes. Keep system color usage where Fluent handles it correctly.

### 5.3 Surfaces to verify and theme

Servy Desktop:

- Window background and title bar
- Top menu, menu items, separators and keyboard focus visuals
- All tabs and their form fields: TextBox, PasswordBox, ComboBox, CheckBox,
  RadioButton, Buttons, info button, group borders, labels and help text
- Imports/Exports/About message boxes remain native (out of scope)
- PasswordPromptWindow and SplashWindow

Servy Manager:

- Window background, title bar, top menu and tabs
- Dashboard Services DataGrid: background, rows, column headers, row hover,
  checked-row background, selection colors, cells, context menus
- Logs tab: DatePickers, ComboBox, keyword TextBox, Logs DataGrid, headers,
  context menus and status/info text
- Performance tab: graph background, grid lines, fill, stroke, labels, borders
- Dependencies tab: TreeView panel background/border, node text, secondary text,
  status icons, hover/selection colors, side list
- Console tab: keep dark terminal look; verify borders, PidBadge, search box,
  ListBox selection, context menu and toolbars
- Service list sidebar and PidBadge control
- SplashWindow

### 5.4 Localization

Add shared strings to `Servy.UI/Resources/Strings.resx` and all translated
`Strings.*.resx` files, plus `Strings.Designer.cs`:

- `Menu_Theme` ("Theme")
- `Theme_System` ("System")
- `Theme_Light` ("Light")
- `Theme_Dark` ("Dark")
- `Msg_ThemeRestartConfirm`
- `Msg_ThemeSaveFailed`

Translations must satisfy `ResourceParityTests`: no unknown keys, no blank
translations, identical format placeholders.

### 5.5 ViewModels and Commands

In both `MainViewModel` classes:

- Expose current theme selection (`IsSystemThemeSelected`, `IsLightThemeSelected`,
  `IsDarkThemeSelected`) and `SetThemeCommand` (parameter `AppTheme`), mirroring
  the language selection properties and `SetLanguageCommand`.
- Read the startup theme from the settings file for the initial checked state.
- Persist and restart only on confirmed change.

## 6. Acceptance Criteria

1. On a Windows 11 machine with Windows app mode set to Dark, launching either
   application with no `Theme` setting shows no white panels in any tab, dialog
   (in-app) or splash screen; all text remains readable.
2. Setting `"Theme": "light"` forces light mode even when Windows is dark.
3. Setting `"Theme": "dark"` forces dark mode even when Windows is light, except
   native Windows dialogs noted in non-goals.
4. Theme menu shows the stored selection in both apps; changing it in one app
   updates the other app's settings file, restarts the app, and the other app
   starts with the new theme when launched next.
5. Invalid/missing `Theme` value falls back to `system` without crashing.
6. All existing UI Automation IDs and names remain present; new theme menu items
   have the required AutomationIds.
7. Light mode is visually equivalent to the current release (no layout shifts
   beyond small Fluent metric differences, all current automation tests pass).
8. Windows High Contrast mode remains readable and is not overridden by custom
   colors.
9. Existing test suites pass; new unit tests cover theme parsing, invalid values,
   settings sync/persistence, switch confirmation/decline/failure, menu selection
   properties, and resource parity.

## 7. Test Plan

Automated:

- `Servy.UI.UnitTests`: `StartupTheme` parsing, `WriteTheme`, `WriteThemeToAll`,
  `ThemeSwitcher` confirm/decline/save-failure/restart, case-insensitive values,
  unknown value fallback.
- `Servy.Manager.UnitTests` / existing Desktop tests: ViewModel selected-state
  properties and `SetThemeCommand`; settings persistence helpers.
- `Servy.UI.IntegrationTests`: `ResourceParityTests` for new keys.
- Existing `AutomationAttributesTests` plus new assertions for theme menu
  AutomationIds if the test pattern applies.

Manual visual QA matrix (Windows 11, 100% and 150% DPI):

- Each app in Light, Dark and System (Windows Light and Windows Dark)
- Every tab in Servy Manager and Servy Desktop
- Password prompt, splash screen, message boxes
- DataGrid hover, checked row, multi-selection; TreeView hover/selection;
  ComboBox dropdown; DatePicker calendar; context menus; disabled controls
- Windows High Contrast check

## 8. Implementation Order

1. Shared theming module (`AppTheme`, startup read/apply, write/sync, switcher).
2. Shared semantic brush dictionaries and App.xaml wiring in both apps.
3. Replace hardcoded colors and `SystemColors` usages across views.
4. Add localized strings and menu items in both apps.
5. Add ViewModel properties/commands and persistence wiring.
6. Automated tests and manual visual QA; fix Fluent control edge cases.

## 9. Risks and Mitigations

- **Fluent theme control regressions**: .NET 10 Fluent styles are newer and may
  alter metrics or have DataGrid/DatePicker defects. Mitigation: apply to one app
  first, test all surfaces, override only broken templates, fallback to explicit
  Fluent resource dictionary if `ThemeMode.System` misbehaves.
- **Layout drift**: fixed 740px desktop form and 22px inputs may need small
  spacing tweaks under Fluent. Mitigation: keep original metrics where required
  and visually diff light mode against the current build.
- **StaticResource traps**: leftover StaticResource references to palette keys
  won't update. Mitigation: grep for theme keys and convert to DynamicResource;
  review all hardcoded color literals.
- **Native dialog mismatch**: forced Dark on a Light Windows keeps native dialogs
  light. Mitigation: default `System` mode; document limitation.
