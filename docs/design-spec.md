# IPbind WPF Design Specification (2.3.168b+)

## Lifecycle-First Architecture & Testability Plan

Every visual proportion, font size, button dimension, and icon size in IPbind's WPF UI is governed by **shared design tokens** declared in `wpf/Themes/Styles.xaml` (as `sys:Double`, `Thickness`, and `FontWeight` resources) and consumed by Views and Styles via resource references. Views do not hardcode arbitrary pixel sizes that drift away from production's design language.

**How this fits the test framework:**
- `WpfFoundationTest` runs `TestDesignSpecAudit()` headlessly on every build, instantiating `AboutView` and `MainWindowView` across Dark and Light themes and 100% / 150% / 175% DPI scales.
- It asserts exact token presence in `Styles.xaml`, actual rendered font sizes, font weights, icon sizes, button heights/widths, dialog width, plain unboxed privacy copy, exact About description copy, and main header/subtitle presence.
- Offscreen visual-tree clipping/overlap audits (`TestVisualTreeLayoutAudit`) and snapshot generation (`--snapshots`) run alongside it so larger typography and controls can never introduce truncation or overlap.
- Any future screen or control added to IPbind must consume these tokens and add its own assertions to `TestDesignSpecAudit()`.

---

## Prod Metric -> WPF Token Table (DIPs at 100% / 96 DPI)

Source of truth: `IPbind.cs` (WinForms prod 2.3.166) verified against real 175% (168 DPI) captures on MateBookX (`prod-dark-main.png`, `prod-dark-about.png`).
Note: WinForms `NewUiFont(px)` uses `GraphicsUnit.Pixel` (1 px at 100% = 1.0 WPF DIP); `UiFont(pt)` uses `GraphicsUnit.Point` (1 pt = 4/3 = 1.333 WPF DIP).

### About Dialog

| Element | Prod WinForms (`IPbind.cs`) | Real 175% Measurement (px -> DIP) | 2.3.167b WPF (Before) | 2.3.168b WPF Token (`Styles.xaml`) | Target DIP / Value |
|---|---|---|---|---|---|
| Client width | `U(500)` | 875 px -> 500.0 DIP | 540 outer (~524 client) | `AboutWindow.DefaultWidth` | `510` outer (~500 client) |
| Body horizontal padding | `padX = 28` | 49 px -> 28.0 DIP | 24 DIP | `AboutBodyPadding` | `28,22,28,18` |
| Icon tile size | `iconPx = 64` | 112 px -> 64.0 DIP | 48 x 48 DIP | `AboutIconSize` | `64` DIP |
| Icon-to-text gap | `16` | 28 px -> 16.0 DIP | 14 DIP | `AboutIconGap` | `16` DIP |
| App title (`IPbind Beta`) | `NewUiFont(22, SemiBold)` | h=52 px -> 29.7 DIP | 20 DIP Bold | `AboutTitleFontSize` | `22` DIP SemiBold |
| Version line | `NewUiFont(14, Bold)` | h=33 px -> 18.9 DIP | 13 DIP Bold | `AboutVersionFontSize` | `14` DIP Bold |
| Header links (`ipbind.com · GitHub`) | `NewUiFont(14, Regular)` | h=33 px -> 18.9 DIP | 12.5 DIP | `AboutBodyFontSize` | `14` DIP Regular |
| Description (tagline) | `NewUiFont(14, Regular)` exact copy | 777x66 px -> 444x37.7 DIP | 13 DIP, reworded | `AboutBodyFontSize` | `14` DIP Regular, exact prod copy |
| Credit & License lines | `NewUiFont(14, Regular)` | — | 13 DIP | `AboutBodyFontSize` | `14` DIP Regular |
| Launch update checkbox | `NewUiFont(14, Regular)` | 721x43 px -> 412x24.6 DIP | 13 DIP | `AboutBodyFontSize` | `14` DIP Regular |
| Privacy note | `NewUiFont(12, Regular)`, **plain text (no box)** | 777x112 px -> 444x64.0 DIP | 11.5 DIP inside card Border | `AboutPrivacyFontSize` | `12` DIP Regular, **unboxed** |
| Status text | `NewUiFont(13, Regular)` | — | 12.5 DIP | `AboutStatusFontSize` | `13` DIP Regular |
| Footer bar height | `16 + 32 + 18 = 66` | — | 52 DIP | `AboutFooterHeight` | `66` DIP (`28,0,28,0` pad) |
| Check for updates button | `14 Regular`, `h=32`, `minW=96`, `padX=16` | 257x56 px -> 146.9x32.0 DIP | 13 DIP, pad 12 | `DialogButtonFontSize`, `DialogButtonHeight`, `DialogButtonMinWidth` | `14` DIP Regular, `h=32`, `minW=96`, `pad=16,0` |
| Close button | `14 SemiBold`, `h=32`, `minW=96`, `padX=16` | 168x56 px -> 96.0x32.0 DIP | 13 DIP, no minW | `PrimaryButtonStyle` + dialog tokens | `14` DIP SemiBold, `h=32`, `minW=96`, `pad=16,0` |

**Exact prod About description copy (mandatory):**
> `One-click Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges`

### Main Window (within Layout C)

| Element | Prod WinForms (`IPbind.cs`) | Real 175% Measurement (px -> DIP) | 2.3.167b WPF (Before) | 2.3.168b WPF Token (`Styles.xaml`) | Target DIP / Value |
|---|---|---|---|---|---|
| App header title | `UiFont(16pt, Bold)` = 21.33 DIP | h=52 px -> 29.7 DIP | Removed | `MainTitleFontSize` | `22` DIP Bold |
| App header subtitle | `UiFont(9pt, Italic)` = 12 DIP | h=60 px -> 34.3 DIP | Removed | `MainSubtitleFontSize` | `13` DIP Italic |
| Step heading text | `UiFont(9pt, Bold)` = 12 DIP | — | 14 DIP SemiBold | `StepHeadingFontSize` | `14.5` DIP SemiBold |
| Body / Secondary button | `13-14` DIP | — | 13 DIP | `BodyFontSize` | `13.5` DIP |
| IP list editor | `Consolas 10pt` = 13.33 DIP | — | 13 DIP | `MonoFontSize` | `13.5` DIP |
| Apply Static IPs button | `h=60`, `UiFont(12pt, Bold)` = 16 DIP | 446x105 px -> 254.9x60.0 DIP | `h=44`, 15 DIP SemiBold | `ActionButtonHeight`, `ActionButtonFontSize` | `h=58` DIP, `16` DIP Bold |
| Return to DHCP button | `h=60`, `UiFont(12pt, Bold)` = 16 DIP | 446x105 px -> 254.9x60.0 DIP | `h=44`, 15 DIP SemiBold | `ActionButtonHeight`, `ActionButtonFontSize` | `h=58` DIP, `16` DIP Bold |
| Accent color (all primary/checked/focus) | Blue | — | `#195AA0` (dark links `#6FA8E0`) | `AccentBrush` / `AccentTextBrush` | Unchanged (`#195AA0` / `#6FA8E0`) |

---

## Visual Verification Checklist

- [ ] Side-by-side prod 2.3.166 vs Beta 2.3.169b at 175% (Dark & Light) for About and Main window.
- [ ] About dialog: 64 DIP icon, 22 DIP title, 14 DIP body/links/checkbox/buttons, exact prod description copy, unboxed 12 DIP privacy note, compact ~500 DIP client width with no dead space on the right, prominent 32 DIP tall / >=96 DIP wide footer buttons.
- [ ] Main window: prominent `IPbind Beta` bold header + italic subtitle, large bold `Apply Static IPs` (green) and `Return to DHCP` (`#195AA0`) buttons, crisp vector icons, zero clipping across 100/150/175/225% DPI.
- [ ] Step 1 / 2 / 3 badge alignment: Step 1 (heading, interface dropdown, Refresh, checkboxes) sits outside any card in the same left column/grid as Steps 2 and 3; badges 1, 2, and 3 share the same screen X center (within 0.5 DIP), same size, and aligned headings across 100%, 150%, and 175% in dark and light; the bound-addresses banner remains its own full-width strip at the top, with square corners while it shows the warning.
- [ ] Simplicity pass (prod restraint): no decorative containers, fewer boxes/borders, more breathing room, clear type hierarchy; every remaining border/panel earns its place.

## About horizontal balance

The About window width is derived from content. The description keeps prod's line break after "equipment". The content width is the width of that first description line, plus 28 DIP padding on each side, so the gap from the left edge to the text equals the gap from the end of the longest line to the right edge, within 1 DIP. The privacy note wraps inside the same content width. Footer buttons stay on the same 28 DIP padding.

- [ ] About right gap equals left padding within 1 DIP at 100/150/175% dark and light.
- [ ] Description wraps after "equipment".
- [ ] Main window default height shows all 8 default IP addresses without scrolling.

## Startup warning ("Before you start") — prod 2.3.166

Measured from `DhcpReminderForm` in `IPbind.cs`.

| Element | Prod |
|---|---|
| Client width | 640 |
| Eyebrow | 12 semibold, amber, "BEFORE YOU START" |
| Title | 22 semibold, "Return to DHCP before joining a live network" |
| Intro | 15 regular, bold "Return to DHCP": "The addresses you bind using this app stay on your selected interface until you click the Return to DHCP button." |
| Replica | 176x60, radius 3, fill #195AA0, 15 bold white, no undo icon |
| Card head / desc | 15 semibold / 13 |
| Lead | 14 regular |
| Rows | heads 15 semibold, desc 13, icons 22 amber |
| Checkboxes | 14: "I’ll click Return to DHCP before I plug into a live network" and "Don’t show this again"; both start unchecked |
| Footer buttons | 150x40, Continue semibold 14, Exit 14 |

Continue stays disabled until the acknowledgement box is ticked, on every launch where the dialog is shown. The dialog is skipped only when `dhcp-reminder-dismissed.txt` exists (written only after Continue with "Don’t show this again").

- [ ] Startup warning copy, type tokens and 640 width match prod (`TestStartupWarningMatchesProd`).
- [ ] Both startup-warning checkboxes start unchecked and Continue starts disabled (`TestStartupWarningMatchesProd`, UIA fresh launch).

## Adapter / notice dialog

Prod `AdapterMissingForm`: width 520, title 22 semibold, message 15, checkbox label "Don’t remind me again" at 15.

- [ ] Notice dialog title 22, message 15, width 520, curly apostrophe (`TestNoticeDialogMatchesProd`).

## Main footer Help

Bottom-right footer order is About, Help, Settings. Help uses `FooterButtonStyle`, a vector book icon, AutomationId `Main.HelpButton`, and opens the Help window.

- [ ] Footer contains About, Help, Settings in that order with `Main.HelpButton` (`TestMainFooterHelpButton`, UIA).
- [ ] Help opens the Help window (UIA).

## Warning risk icons and dialog footer buttons

- [ ] Warning risk-row icons copy prod 2.3.166 DhcpReminderForm.VectorIcon: 22 DIP, 1.6 stroke, slashed globe, two linked network devices, and shield with an exclamation. The row glyphs in prod are stroked vectors; only the header triangle is filled. Amber is #FFC83D in dark and #9C5C00 in light.
- [ ] Warning and notice footer buttons are 150x40 DIP, 14 DIP type (LargeDialogPrimaryButtonStyle, LargeDialogSecondaryButtonStyle). Primary buttons keep #195AA0.
- [ ] Notice footer: padding 32 left/right, 18 top, 22 bottom. The checkbox is above the OK button with a 16 DIP gap; without the checkbox the OK button takes its place.
- [ ] About footer buttons are 32 DIP high, at least 96 DIP wide, 14 DIP type. Beta-only Settings and Help use the same tokens. Privacy consent uses prod's 100x32 and 98x32 buttons.

## Stage 9: prod colors, corners and spacing

- [ ] Warning description, sub-line, risk descriptions and "Don't show this again" use prod muted text: #C8C8C8 dark, #5A5A5A light (`TestStage9ProdGaps`).
- [ ] Warning replica panel is #1F1F1F with #3A3A3A border in dark, white with #C8C8C8 border in light.
- [ ] Dialog, footer and main-window buttons are square, matching prod FlatStyle.Flat buttons. Only the replicated Return to DHCP image inside the warning keeps prod's 3 DIP radius.
- [ ] Checkboxes use prod radii: 3 DIP for dialog RoundCheckBox, 2 DIP for main-window ThemedCheckBox. This supersedes the stage-7 square checkbox request.
- [ ] Notice message uses natural line spacing; live notice height is within 2 px of prod at 175%.
- [ ] Settings and Help footers use DialogFooterBrush: #202020 dark, #EBEBEB light.

## Stage 10: gold and shared buttons

- [ ] Warning style D (2.3.169b). The main-window bound-addresses banner uses square corners, a 4 DIP solid #EFB100 left bar, and a tinted background (#FFF8DB light, #373328 dark) in both themes. Its icon is a solid #EFB100 triangle with a black exclamation mark in both themes. When the banner is green, the original border, padding and corners return. In light mode, console WARN rows and footer WARN text use the normal text colour #1C1D1F; the footer dot stays gold. Dark mode keeps console WARN and footer WARN text #EFB100.
- [ ] The bound-addresses banner has no divider or separator between the gateway link and Show Current in either theme. A 20 DIP gap separates them so they do not touch (TestWarningStyleD). Show Current has its own neutral border: #C8C8C8 light, #808080 dark.
- [ ] Startup Before you start and Interface not connected use the original 168b appearance in both themes, without the D panel or left bar. The only style difference from that appearance is the light BEFORE YOU START eyebrow, which uses the primary text colour #1C1D1F; dark remains #EFB100 (TestWarningStyleD). There are also two position changes in both themes: each of the three startup risk icons is vertically centered on its whole two-line text group (bold title plus gray description), within 1 device px, and the Interface not connected header icon stays centered on its single title line (TestRiskIconCentering), and the text beside the Return to DHCP example is centered on that button.
- [ ] Apply Static IPs normal fill is prod `UiCopy.ApplyButtonBack` rgb(46,125,50) #2E7D32. Return to DHCP normal fill is prod `UiCopy.DhcpButtonBack` rgb(25,90,160) #195AA0.
- [ ] Prod flat hover is the button colour scaled by 1.2 when brightness is below 0.5: Apply #37963C, Return #1E6CC0. Prod flat pressed is `ControlPaint.LightLight` of the fill, scaled by 1.2: Apply #75BC79, Return #6899D1. Disabled keeps the normal fill and uses `ControlPaint.Dark` text: Apply #102911, Return #091E35. Both have BorderSize 0.
- [ ] Apply and Return stay 58 DIP high, 16 Bold, with no glyph prefix.
- [ ] The warning replica matches the main Return button: #195AA0, square corners, no border, 16 Bold, no glyph.
- [ ] Dialog footer buttons use the main secondary button family (`SecondaryButtonStyle`): same fill, border, hover, pressed, square corners, and 13.5 regular type.
- [ ] `ButtonCornerRadius` is 0, and every button template radius is 0.

## Launch update banner (2.3.169b)

- [ ] Launch update banner: on the real main window, the launch update banner is visible onscreen when a newer version exists and "Check for updates at launch" is enabled. It names the newer version, and Later hides it (2.3.169b regression; `TestLaunchUpdateBannerReachesView`).

## Disconnected interface confirmation (2.3.169b)

- [ ] Apply Static IPs on an interface that is Down shows the app's themed "Interface not connected" dialog over the main window in dark and light themes, with a stroked #EFB100 warning icon and shared square Yes/No buttons. Enter, Esc and closing the dialog cancel; Yes continues. No native Windows message box appears (2.3.169b regression; `TestDisconnectedInterfaceDialog`).

## Theme setting (2.3.169b)

- [ ] Settings > General lists Dark, Light, Auto (match Windows). A new install or an upgrade without theme.txt opens Dark. Choosing Light or Auto changes every open window and its title bar without a restart, and the choice remains after restarting. The gold warning colour stays #EFB100 in both themes; in light mode the BEFORE YOU START eyebrow and WARN text use the primary text colour instead (`TestThemeSettings`, UIA).

## Uninstaller and reinstall (2.3.169b)

- [ ] Uninstall prompt: the visible gap between the "Also remove all IPbind Beta data" checkbox and its label is 8 DIP (6-10) at 100%, 150% and 175%. The checkbox is centered on the first text line, clicking the label toggles it, and neither is clipped. Tasks and Finish pages were checked as well; they use Inno's native checklist.
- [ ] Uninstall with "Also remove all IPbind Beta data" checked removes the install directory and the app data. Reinstalling into an empty folder left by an older uninstaller, or into a folder containing only IPbind files, shows no "Folder Exists" warning. A folder counts as IPbind's only when it holds the real IPbind exe (its version resource names IPbind) or is the registered install folder; a folder holding only generic names such as LICENSE.txt or update-error.txt, or one that cannot be listed, still gets the warning. Uninstalling keeps user files and subfolders inside the install folder. Installing into an unrelated non-empty folder still shows the warning.

## Help PDF export and startup reminder (2.3.169b)

- [ ] Every Help topic that offers Export PDF produces a PDF whose extracted text contains every heading and paragraph shown in that Help topic, in the same order and with the same characters. "What is this app actually doing?" includes the diagram (drawn as vector art), the headline callout, "Same street, same range", both "What DHCP is" paragraphs, and "Advanced: Gateway support (optional)" with its italic disclaimer (TestHelpPdfMatchesView). The CIDR export stays one centered page and passes .github/test/check_pdf.py.
- [ ] In the startup "Before you start" dialog, the text beside the Return to DHCP replica is vertically centered on that button: the visible ink from the heading's cap top to the last line's descender is within 2 DIP of the button's vertical center at 100%, 150% and 175% (TestReminderCardInkCenter).
- [ ] The What PDF stays at 2 pages, and Same street, same range starts page 2. Help PDF body leading is at least 1.35. Prose, band titles, the title, subtitle and footer share one left edge at 35 pt, within 1 pt. Shared Help content uses curly quotes, and the PDF has no straight quotes (TestDarkWarningBaselineAndPdfLayout).
- [ ] The three startup risk icons (no internet, device offline, shield) are vertically centered on their whole two-line text group, the bold title plus the gray description: rendered icon ink center differs from the midpoint of that group by at most 1 device px at 100%, 150% and 175%, in both themes, both offscreen and in the dialog window. The confirm dialog header icon stays centered on its single title line, within 0.5 DIP (TestRiskIconCentering). Standing rule: an icon, glyph or button beside a block of text is vertically centered on the whole text block, never just its first line.
- [ ] Startup and confirm dialogs use the same visual tree and layout bounds in light and dark themes; differences come only from theme colour resources (TestWarningDialogsSameStructure).
