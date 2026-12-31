# IPbind WPF Beta Architecture & Lifecycle Plan

## 1. Build Approach: Plain `csc.exe` + Embedded XAML ResourceDictionaries + C# Views

IPbind ships as a single self-contained `.exe` targeting the built-in .NET Framework 4.x runtime with zero SDK or MSBuild dependency. To preserve that constraint while adopting WPF for the Beta channel:

- **Compiler**: `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` via `Build-Exe.ps1`.
- **Prod vs. Beta separation**:
  - `-Channel prod` compiles `IPbind.cs` + `Version.cs` + `app.manifest` (WinForms UI, 100% unchanged).
  - `-Channel beta` compiles `IPbind.cs` + `Version.cs` + `wpf/**/*.cs` with `/define:IPBIND_WPF` and `/main:IPbind.Wpf.WpfProgram`, referencing the in-box WPF assemblies (`PresentationFramework.dll`, `PresentationCore.dll`, `WindowsBase.dll`, `System.Xaml.dll`) and `app-beta.manifest` (`PerMonitorV2`).
- **Why embedded XAML ResourceDictionaries + C# Views (no MSBuild/BAML)**:
  - `ControlTemplate` creation in WPF via `FrameworkElementFactory` is deprecated by Microsoft and breaks down on complex templates (`ComboBox` popup, `ScrollBar`, `CheckBox` vector checkmark, visual triggers).
  - Embedding `wpf/Themes/ThemeDark.xaml`, `ThemeLight.xaml`, and `Styles.xaml` via `/resource:` and loading them with `XamlReader.Load` gives full, reviewable XAML styling with zero BAML/MSBuild build steps.
  - Windows and Views are written in strongly typed C# (`wpf/Views/*.cs`), eliminating fragile `FindName` lookups while getting full `/warnaserror+` compiler checking.
  - Headless unit tests parse every embedded `.xaml` dictionary at test time so XAML typos fail fast before any UI launch.

## 2. Visual System & High-DPI Design

- **Single accent color**: `#195AA0` (Return to DHCP blue) across checked checkboxes, Return button, focus rings, and selections. Dark-theme links use `#6FA8E0` (lighter tint of the same hue for contrast); light-theme links use `#195AA0`.
- **Vector-only visuals**: All UI icons are `StreamGeometry` / `Path` vectors (`wpf/Infrastructure/VectorIcons.cs`, 24x24 viewbox, 1.5-DIP rounded strokes). No raster bitmaps except the Win32 application icon.
- **Per-Monitor DPI v2**: `app-beta.manifest` declares `PerMonitorV2`. All views enable `UseLayoutRounding=true`, `SnapsToDevicePixels=true`, and `TextFormattingMode=Display`, with 1-DIP hairline borders. Title bar stays dark via DWM (`DWMWA_USE_IMMERSIVE_DARK_MODE`).

## 3. Core Architecture & Testability

```
wpf/
  Infrastructure/
    AutomationIds.cs    # Single source of truth for UI Automation IDs
    ThemeManager.cs     # Loads embedded XAML themes/styles + DWM dark title bar
    VectorIcons.cs      # Pure vector StreamGeometry icon factory
    ViewModelBase.cs    # INotifyPropertyChanged + RelayCommand
  Services/
    INetworkService.cs  # Network/settings interface + deterministic FakeNetworkService
    LegacyEngineBridge.cs # RealNetworkService wrapping IPbind.cs engine logic
  ViewModels/
    MainWindowViewModel.cs # Layout-C state, commands, banner, console entries
  Views/
    MainWindowView.cs   # Layout-C UserControl (renderable offscreen & in window)
    MainWindow.cs       # Top-level Window hosting MainWindowView
  Themes/
    ThemeDark.xaml
    ThemeLight.xaml
    Styles.xaml
  WpfProgram.cs         # Beta entry point
```

- **Logic reuse**: `RealNetworkService` delegates apply, return-to-DHCP, Keep DHCP coexistence, ARP probing, DHCP-subnet overlap safety, DNS registration preservation, gateway routing, `AdapterMemory`, and `SettingsStore` directly to the existing tested engine in `IPbind.cs` via a headless `partial class MainForm` bridge—zero duplication and zero risk to prod.
- **Headless testing**:
  - `MainWindowViewModel` binds exclusively to `INetworkService`. `FakeNetworkService` exercises every state transition (initial load, adapter switch, Show All, Keep DHCP, Save/Restore, Show Current, Apply -> Amber banner, Return -> Green banner, Clear, Gateway link, CIDR link) with zero OS side effects.
  - `AutomationIds` assigns a stable `AutomationProperties.AutomationId` to every interactive and status control for Windows UI Automation suites.
- **Offscreen DPI/Theme Snapshot & Clipping Harness**:
  - `MainWindowView` is a standalone `UserControl` rendered offscreen via `RenderTargetBitmap` at 100%, 150%, 175%, and 225% DPI in both dark and light themes (`.github/test/WpfFoundationTest.cs`).
  - Planned next (Stage 2b): automated visual-tree clipping and sibling-overlap assertions across every scale and every screen.

## 4. Feature Extension Plan (Stage 2b and Beyond)

Adding a new window or feature follows the same pattern:
1. Define a ViewModel + service interface (no WPF types in logic) and add headless unit tests.
2. Add `AutomationId` constants in `AutomationIds.cs`.
3. Build the View as a `UserControl` hosted in a themed `Window`, reusing `ThemeDark/Light.xaml`, `Styles.xaml`, and `VectorIcons`.
4. Register the View in the offscreen snapshot + clipping harness at 100/150/175/225% light & dark.

Upcoming screens in 2.3.167b:
- **Settings window** (tabs: General [includes "Reset dismissed warning popups"], Gateway, Storage [portable copy only]), wired to `SettingsStore`.
- **About window** (version, privacy disclosure, update check).
- **Help window** with topic registry, starting with the **CIDR Notation & Subnet Reference** topic (computed /0–/32 table, private/localhost ranges, last-octet binary) opened from the main window's `CIDR` link, plus built-in offline **Export PDF** for every Help topic. Footer reserves a slot between About and Settings for the future Help button and manual-IP guide.
- **Popups** (DHCP reminder, Adapter missing, Update failed, Privacy consent).

## 5. Theme setting (2.3.169b)

- `ThemeMode` is Dark, Light or Auto. `ThemeSettings` reads and writes `theme.txt` through `SettingsStore`, alongside `update-check.txt`, so installed and portable copies keep separate settings. A missing, invalid or unreadable file means Dark.
- The pure resolver is `ThemeManager.ResolveTheme(mode, windowsValue)`. `ThemeController` owns the current mode and theme. `--dark` and `--light` override it for that run until the user chooses a theme in Settings.
- Every app window registers with `ThemeManager` when it is created. A change reapplies resources and the title bar to all registered and open windows, and reuses the saved choice for windows created later.
- In Auto mode, `SystemEvents.UserPreferenceChanged` is marshalled to the UI dispatcher. The subscription ends when the app exits.
- Tests: `TestThemeSettings` covers defaults, persistence, resolution and live changes across windows; the UIA suite checks the real main window background. Add a new theme by extending `ThemeMode`, the serialization in `ThemeSettings`, the resolver and the choices in `SettingsViewModel.ThemeChoices`.
