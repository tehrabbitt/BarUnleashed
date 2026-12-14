# BarUnleashed.App

The Avalonia 12 desktop app: shell, core services, theme, reusable controls and the first pages (Connect, Home, Timer, About). Contributors add pages and modules without editing the files listed here, except for one line in a catalog.

Build: `dotnet build BarUnleashed.App`. Tests: `dotnet test tests/BarUnleashed.App.Tests`. Portable exe:
`dotnet publish BarUnleashed.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`

## Folder map

| Path | What |
|---|---|
| `Program.cs`, `App.axaml(.cs)`, `AppOptions.cs`, `Strings.cs` | Entry, startup, command line, every UI string |
| `Services/` | `AppServices` (composition root), `DeviceSession`, `SettingsService`, `TimerFacade`, `NavigationService`, `DialogService`, `TrayService`, `SessionBanners`, `ViewRegistry`, `SingleInstance`, `HeadlessRunner`, `DemoScript` |
| `Pages/PageCatalog.cs` | The single list of pages |
| `Pages/<Name>/` | One folder per page: view, view model, descriptor |
| `Modules/IAppModule.cs`, `Modules/ModuleCatalog.cs` | Extension seam for transports and background features |
| `Shell/` | Main window, banner, toast and sheet hosts, confirm sheet, converters |
| `Controls/` | Reusable controls (below) |
| `Styles/` | `Theme.axaml` (palette, brushes, fonts, shapes), `Controls.axaml` (control themes), `Styles.axaml` (classes), `Icons.axaml` (generated icon geometries) |
| `Assets/` | Fonts (JetBrains Mono), window and tray icons |
| `Tools/` | `make_icons.py` (icon geometries), `make_art.py` (window and tray icons) |

## Adding a page

1. Create `Pages/<Name>/` with `<Name>PageView.axaml` (+ `.axaml.cs` that only calls `InitializeComponent()`), and `<Name>PageViewModel.cs`.
2. The view model derives from `PageViewModel` and takes `AppServices` in its constructor:
   ```csharp
   public sealed partial class WifiPageViewModel(AppServices services) : PageViewModel(services)
   {
       protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct) { /* load; ct ends when the user leaves */ }
       protected override void OnNavigatedFrom() { }
   }
   ```
   `Services`, `Session`, `Dialogs`, `Navigation` are available as properties; `PageToken` is cancelled on leave. Set `IsBusy` while loading. Override `IsReadyForScreenshot` if the page needs more than its load to look complete. Unsubscribe from service events in `Dispose()`.
3. Put the descriptor next to the view model:
   ```csharp
   public static class WifiPage
   {
       public static PageDescriptor Descriptor { get; } =
           PageDescriptor.Create<WifiPageView, WifiPageViewModel>(PageIds.Wifi, Strings.PageWifi, "Icon.Wifi", 40, s => new WifiPageViewModel(s))
           with { HomeTileText = Strings.HomeTileWifi };
   }
   ```
   Descriptor fields: `Id`, `Title`, `Icon` (resource key), `Order` (rail and home order), `AdvancedOnly`, `ShowInNavigation` (default true), `HomeTileText` (null: no home tile), `KeepAlive` (default true: view and view model survive navigation), `FullBleed`.
4. Add one line to `Pages/PageCatalog.cs`. If a `PageDescriptor.Placeholder(...)` line with your id exists (settings, wifi, firmware, draw, apps, lan, bluetooth), replace it. Placeholders show a "on its way" page and a "Soon" badge on the home tile.
5. Strings go into `Strings.cs` as constants, used from XAML with `{x:Static app:Strings.X}`.
6. Navigate with `Navigation.Navigate(PageIds.X, parameter)`. Unknown ids show the placeholder page. `Navigation.IsRegistered(id)` tells whether a real page exists.

View conventions: root is `ScrollViewer` > `StackPanel Classes="page"` (adds margins, max width 1080, spacing 18; add `narrow` for 820). Use `Border Classes="card"` for surfaces, `Border Classes="list"` for a card of rows, `c:SectionHeader` for section titles, `c:AdaptiveGrid` instead of fixed grids. Compiled bindings are on: set `x:DataType` on every view and data template.

## Adding a module

1. Implement `IAppModule` in your project (`Id`, `Initialize(AppServices)`, optional `Pages`, `TrayItems`, `StartAsync`, `DisposeAsync`).
2. Reference your project from `BarUnleashed.App.csproj` and add one line to `Modules/ModuleCatalog.cs`, for example `() => OperatingSystem.IsWindows() ? new BleModule() : null,`.
3. Order of calls: constructed, `Initialize` on the UI thread (before any page is shown), `Pages` registered (a page with a placeholder id replaces the placeholder), tray items read when the tray is built, `StartAsync` after the window exists, `DisposeAsync` on quit.
4. In `Initialize`, register your own singletons with `services.Add(myService)`; other code reads them with `services.Get<T>()` or `TryGet<T>()`.
5. Transports: `services.Session.AddTransportFactory(ep => ...)` returns an `IDeviceTransport` (Link) for endpoints you own, or null. Feed discovered endpoints into `services.Session.Connections` (`AddOrUpdateEndpoint`, `Attach(IMdnsBrowser)`); `services.Session.StartLanDiscovery(tokenProvider)` starts the built-in mDNS browser.

## Services (`AppServices`)

`AppServices.Current` or the instance passed to page factories and modules. All service properties and events change on the UI thread.

| Service | Use |
|---|---|
| `Settings` (`SettingsService`) | `AdvancedMode` (observable), `AutoSetDeviceClock`, `StartMinimized`, `MinimizeToTray`, `Get/Set/GetBool/SetBool(key)` for free form values (prefix keys with your page or module id), `Store` (Core `SettingsStore`, tokens, known devices). File `BarUnleashed.settings.json` next to the exe |
| `Session` (`DeviceSession`) | `Status` (`Starting`, `NoAdapter`, `DriverMissing`, `Waking`, `Connecting`, `Connected`), `IsConnected`, `UsbState`, `Devices`, `CurrentDevice`, `Endpoint`, `Client` (Core `IBusyBarClient`), `Capabilities`, `DeviceStatus`, `Live` (Link `DeviceLiveState`), `FrontImage`, `StreamState`, `IsClientLimit`, `StreamTrouble`, `Clock`, `ClockOffset`, `ClockMismatch`, `AvailableUpdate`, `DisplayName`, `BatteryPercent`, `IsCharging`, `WifiConnected`. Events `Connected`, `Disconnected`, `ChangeReceived`, `FrameArrived`, `InputReceived`. Methods `RunAsync(...)`, `SetDeviceClockAsync()`, `RefreshStatusAsync()`, `SelectDeviceAsync()`, `ProbeNow()` |
| `Timer` (`TimerFacade`) | `State` (`NoDevice`, `Idle`, `Running`, `Paused`, `PhaseEnded`, `SessionEnded`), `View` (Core `TimerView`), `RemainingText`, `UntilText`, `Progress`, `HasProgress`, `PhaseLabel`, `CycleText`, `BusyProfile`, `CustomProfile`, `Changed` event (4 times a second). Commands `Start*Async`, `PauseAsync`, `ResumeAsync`, `TogglePauseAsync`, `SkipAsync`, `RestartPhaseAsync`, `AddTimeAsync`, `StopAsync`, `Finish`, `RunAgainAsync`, `SaveProfileAsync` |
| `Navigation` (`NavigationService`) | `Navigate`, `GoBack`, `Current`, `CurrentId`, `IsRegistered`, `Register` |
| `Dialogs` (`DialogService`) | Toasts, banners, sheets, confirmations (below) |
| `Tray` (`TrayService`) | Null in headless runs |

Device calls: always go through `Session.RunAsync`:
```csharp
var wifi = await Session.RunAsync((c, ct) => c.Wifi.GetStatusAsync(ct));      // null on failure, toast shown
var ok = await Session.RunAsync((c, ct) => c.Name.SetAsync("Desk", ct));      // bool
var quiet = await Session.RunAsync((c, ct) => c.Ble.GetStatusAsync(ct), toastErrors: false);
```
Calls are cancelled when the bar disconnects. Pass `PageToken` as the last argument to also cancel on leave. Errors become friendly toasts (`ErrorText.Friendly`).

## Dialogs, sheets, toasts, banners

```csharp
Dialogs.ShowToast("Saved", ToastKind.Success);                                // Info, Success, Warning, Error
Dialogs.ShowToast("Clock is off", ToastKind.Warning, "Fix", () => ...);        // with an action
Dialogs.ShowError(ex);                                                         // friendly text for any exception
var ok = await Dialogs.ConfirmAsync("Forget network?", "The bar disconnects.", "Forget", destructive: true);
var result = await Dialogs.ShowSheetAsync("Edit name", new NameEditorViewModel(...), maxWidth: 480);
Dialogs.CloseSheet(value);                                                     // from inside the sheet
Dialogs.SetBanner(new BannerItem { Id = "wifi.offline", Title = "...", Text = "...", Kind = BannerKind.Warning, ActionText = "Fix", ActionCommand = ..., CanDismiss = true });
Dialogs.ClearBanner("wifi.offline");
```
Sheet content is a `Control` or a view model registered once with `ViewRegistry.Register<MyViewModel, MyView>()` (call it in your descriptor's static constructor or module `Initialize`). Flyouts are plain Avalonia `Button.Flyout`. Core banners (stream failure, client limit, clock mismatch, update available) are managed by `SessionBanners`.

## Theme resource keys

Colours (`Color.*`) and brushes (`Brush.*`): `Base` #212121, `Card` #151515, `CardRaised`, `Control`, `ControlHover`, `ControlPressed`, `Hairline` (white 20 %), `HairlineSoft`, `Accent` #FF5C16, `AccentHover`, `AccentPressed`, `AccentSoft`, `Work` #FC1100, `Rest` #00AC34, `Purple` #8A2BE2 (Advanced mode, focus, Rabbit-Labs mark only), `PurpleSoft`, `Warning`, `Danger`, `Success`, `TextPrimary`, `TextSecondary`, `TextTertiary`, `TextDisabled`, `Brush.Scrim`.
Gradients: `Brush.WorkGradient`, `Brush.RestGradient`, `Brush.FinishedGradient`, `Brush.PausedGradient`, `Brush.HeroGradient`, `Brush.AccentGlow`.
Fonts: `Font.Ui` (Inter), `Font.Mono` (JetBrains Mono). Shapes: `Radius.Card` 20, `Radius.Inner` 14, `Radius.Pill`, `Pad.Card`.
Icons: `Icon.*` StreamGeometry keys in `Styles/Icons.axaml` (regenerate with `Tools/make_icons.py`, add names to its table) plus `Icon.Infinity`, `Icon.Minimize`, `Icon.Maximize`, `Icon.Minus`, `Glyph.Rabbit` in `Theme.axaml`. Use with `<PathIcon Data="{DynamicResource Icon.Wifi}" />`; from a binding use `Converter={x:Static shell:Converters.Icon}` on the key string.

Classes: `TextBlock` `display`, `h1`, `h2`, `h3`, `body`, `caption`, `overline`, `mono`, `purple`. `Button` `accent`, `ghost`, `glass` (on gradients), `solidwhite`, `danger`, `link`, `large`, `small`, `icon`, `round`, `tile` (clickable card), `nav`. `Border` `card`, `hero`, `list`, `group`, `divider`, `iconbadge`, `callout`, `soon`. `StackPanel` `page`, `page narrow`. Themes by key: `AdvancedToggle` (ToggleButton), `TrackProgress` (ProgressBar).

## Reusable controls (`xmlns:c="using:BarUnleashed.App.Controls"`)

| Control | Purpose |
|---|---|
| `BarMirror` | Live 72 x 16 front display as LED dots in a drawn bar body. `Image` (Link `ScreenImage`, bind `Session.FrontImage`), `IsLive`, `ShowBody`, `MaxDotSize` |
| `SettingRow` | Icon, title, description, value, trailing content (toggle, combo), chevron, `Command` |
| `SectionHeader` | Title, description, trailing content |
| `StatusChip` | Pill with dot or icon and text, optional content (for example a battery) |
| `BatteryIndicator` | `Level`, `IsCharging` |
| `NumberStepper` | Minus, value, plus; `IsDuration` shows minutes as "1h 30m" |
| `SegmentedControl` | Pill single choice (a ListBox) |
| `AdaptiveGrid` | Reflowing equal columns (`MinItemWidth`, `Spacing`, `MaxColumns`) |
| `Spinner` | Indeterminate spinner |
| `RabbitGlyph`, `UsbIllustration` | Original artwork |
| `ToggleSwitch` | Restyled globally (pill track, sliding knob) |

## Command line and screenshots

| Switch | Effect |
|---|---|
| `--sim [scenario]` | Hosts `BarUnleashed.Simulator` in-process on a free loopback port and connects to it through the normal USB probe |
| `--screen <pageId>` | First page |
| `--advanced` | Advanced mode on |
| `--size WxH` | Window size |
| `--screenshot <file.png>` | Headless (Avalonia.Headless + Skia): waits until the page is ready and live data arrived, saves a PNG, exits |
| `--wait <s>` | Extra settle time before the screenshot (default 1.5) |
| `--demo <state>` | With `--sim`: `paused`, `interval`, `infinite`, `phase-end`, `done`, `profile-sheet`, `notices`, `toast`, `confirm`, `clock-off`, `unplug`, `replug`; `waking` without a simulator |
| `--minimized`, `--settings <file>`, `--multi` | Start in the tray, other settings file, allow a second instance |

Example: `dotnet BarUnleashed.dll --sim rest-phase --screen timer --size 820x900 --screenshot shots/timer.png`. Headless runs use a temporary settings file and never write next to the exe.
