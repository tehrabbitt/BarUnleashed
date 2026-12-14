# BarUnleashed.App notes

Assumptions and choices made while building the shell.

- Theme: the Fluent2 theme is loaded for the controls we do not restyle (ComboBox, TextBox, ScrollViewer, Flyout). Button, ToggleSwitch, ProgressBar (by key), the segmented control and our own controls have full control themes in `Styles/Controls.axaml`, so their look does not depend on Fluent2 internals.
- Window chrome: `ExtendClientAreaToDecorationsHint` with `WindowDecorations="BorderOnly"`, our own title bar marked `WindowDecorationProperties.ElementRole="TitleBar"` and interactive children marked `User`. Caption buttons are ours and call the window directly (no `MinimizeButton` roles), so Windows 11 snap layouts on hover are not offered. Verify the resize border on Windows.
- The state stream full snapshot does not include the firmware update check (spec 03), so `DeviceSession` reads `GET /api/update/status` once on connect and then follows `FirmwareCheckChanged` from the stream.
- Timer commands: when the stream is connected the facade builds the next snapshot from the projected stream snapshot (no read before write) and confirms by waiting up to 2.5 s for the stream to echo a snapshot at least as new; otherwise it reads back. If the bar did not adopt it the UI reverts and offers "Set bar time".
- Phase end is detected when an interval session moves to a later phase paused at full length (autostart off). Session end is shown when an active session ends by time (remaining under 2.5 s or the projection says it ended), not when the user stops it.
- A SIMPLE snapshot carries no total time. Progress for a simple session is shown only when the total is known: started by this app, or the card id matches a profile.
- Mirror: the front display is drawn as square LED dots with a 1 px gap at whole-pixel sizes; black pixels show as dim LEDs.
- Single instance uses a named mutex plus a named pipe (`BarUnleashed.SingleInstance.<user>`); a second launch asks the first to show its window. Skipped with `--sim` and `--multi`.
- Closing the window hides it to the tray when `MinimizeToTray` is on (default) and a tray exists; Quit is in the tray menu.
- The simulator project is referenced so `--sim` works in every build. It pulls in ASP.NET Core and makes the single-file exe larger (about 140 MB).
- Settings file: `BarUnleashed.settings.json` next to the exe (the Core default name is not used so the file is recognisable).
