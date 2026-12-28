# Ally Z1E AI

Game launcher and per-game tuning for the ASUS ROG Ally with the Ryzen Z1 Extreme (Radeon 780M), on Windows. Fork of OptiScaler Client 1.1.0, GPL-3.0-or-later. Answer in the language the user writes in; text visible in the app is English by default.

## Layout

- `/` — the app: C#, Avalonia 11, .NET 10. Assembly `OptiscalerClient`, installed as `AllyZ1EAI`, data in `%AppData%\AllyZ1EAI`.
  - `Views/MainWindow.*.cs` — desktop mode. `MainWindow.Spotlight.cs` holds the highlight panel, Play and the switch to handheld mode.
  - `Views/HandheldWindow.axaml` — full screen mode. The main window stays hidden and owns the library.
  - `Views/Controls/GameBackdrop.cs` — the art behind both modes; it also sets `BrGame`, the colour of the game on screen. `Services/GameMetadataService.Art.cs` finds the background and logo, `Helpers/ArtColors.cs` reads their colours. Outside **Play** and the FPS, use the fixed palette in `App.axaml`.
  - `Helpers/GameLaunchHelper.cs` — what to start for each store. `UpscaleRouteHelper.cs` — recommended route. `MeasurementHistory.cs` — reads the measurements.
  - `Helpers/GameLimiter.cs` — power and FPS limits per game: applies, watches the game, restores. `Services/AllyLimitHardware.cs` talks to the ASUS and AMD drivers. `Views/MainWindow.Limits.cs` — its controls.
  - `Views/OverlayWindow.axaml(.cs)`, `Views/MainWindow.Overlay.cs` — the in-game overlay, shown while View is held. It must never take the focus nor load anything into the game.
  - `Models/GraphicsTuning.cs` — the automatic upscaler: chooses from the results of earlier sessions. `ApplyTunedGraphics` and `RestoreTunedGraphics` in `GameInstallationService.cs` write OptiScaler.ini, `Views/MainWindow.Graphics.cs` connects it. The order of its choices is a judgement about image quality; revise it with real comparisons.
  - `Helpers/PowerTuner.cs` — the Auto power limit: one FPS reading per second in, watts out. No hardware or clock inside; `PowerTunerTests` runs it against a made-up game, so its thresholds still need tuning with real games.
  - `Languages/Strings.*.axaml` — 15 languages. A new key must exist in all of them; a test checks it.
- `escalador/` — universal scaler, Rust: Windows Graphics Capture, a small CNN in D3D11 compute and a click-through overlay. Code in Spanish, visible text in English.
- `installer/` — installer window, Rust. `pack.sh` appends Velopack's setup to it.
- `tools/bench/measure.ps1` — measures FPS and watts with PresentMon. `tools/languages` — Blood against Rust. `tools/icon` — draws the icon.

`_games` is what the current filter shows, `_allGames` is the library. Always save `_allGames`.

## Build and test

```
dotnet build OptiscalerClient.csproj
dotnet test tests/Optiscaler-Client.Tests/Optiscaler-Client.Tests.csproj
dotnet test tests/Optiscaler-Client.AppTests/Optiscaler-Client.AppTests.csproj
dotnet test tests/Optiscaler-Client.UiTests/Optiscaler-Client.UiTests.csproj
cargo test --release --manifest-path escalador/Cargo.toml
cargo test --release --manifest-path installer/Cargo.toml
powershell -ExecutionPolicy Bypass -File tools/bench/test-measure.ps1
```

Pushing to `main` with a new `<Version>` in the csproj publishes a release. It needs a matching block in `CHANGELOG.md` (`scripts/check-changelog.sh`). Installed apps update by themselves.

## Rules

- Never add DLLs to a game with anti-cheat. For Elden Ring that means playing offline without EAC, or using only its own options or the universal scaler.
- Never send watts outside 7–30, nor ACPI values other than the ones in `AllyLimitHardware.cs`.
- Report only measured numbers, with resolution, quality, TDP and number of runs. Say what was not measured.
- Do not capture the whole screen: it can contain private things. Capture the app's own window.
- The user plays; ask before closing a game or changing system settings.

## What has never been tested on the console

Everything below was only checked on a laptop, with synthetic data or offscreen. Go in order and write down what fails.

1. Installer: opens, installs with the gamepad's A button, and **Open** works.
2. Update: a console with an older version gets the latest one after a restart and keeps its games.
3. Handheld mode: starts by itself, fits 1920x1080 at the console's display scale, and A, X, Y, B, L1, R1, the right stick and touch respond. The art loads and changes without stutter, also in games that are not from Steam. The gamepad must do nothing in the launcher while a game is in front.
4. Play: Steam, Epic, Xbox and a manually added game. Closing the game returns to the launcher.
5. Limits: with a game at 10 W and 30 FPS, check with Armoury Crate's overlay that both hold, that they hold after sleeping and after plugging the charger, and that both are undone when the game closes. Try it starting from Silent, Performance, Turbo and Manual. Then kill the app while playing and check that opening it again restores them. Whether the FPS limit works in each game depends on AMD's driver.
6. Auto power: first check that the driver's frame rate matches the game's own counter or PresentMon (also with frame generation, and in full screen and borderless). Then, with a 45 FPS limit, note the watts it settles at, and compare with fixed limits one step below and above. Watch for visible stutter when it lowers the limit, a cutscene locked at 30, a loading screen, and unplugging the charger above 25 W. The debug window logs each session's average.
7. Scaler: `escalador\Measure-scaler.cmd` with games closed (cost on the 780M), then over a real game in a 1280x720 window, with View + R3 and the tray menu.
8. Overlay: in a borderless game, hold View. Check that it shows, that the game keeps the focus and does not pause or minimize, that touching the panel does not either, that the limits change at once, and that it closes on release. Then try exclusive full screen, a game started from Steam, and handheld and desktop modes. Note what View does in each game and whether Armoury Crate reacts to it.
9. Automatic upscaler: with a game without anti-cheat and OptiScaler with FSR 4, turn it on and play three sessions with a target it cannot reach at Quality. In each one, check in OptiScaler's own menu that the upscaler and the ratio are the ones the app says (above all that it is FSR 4 and not FSR 3), and that the app's average is close to PresentMon's. Then turn it off and compare OptiScaler.ini with a copy made before.
10. First measurement: Elden Ring, offline without EAC, `native`, 15 W, unplugged. Then 3 runs per technology on the same path, and the same at 25 W.

Results go to `Documents\AllyZ1E-mediciones\resumen.csv`. The app shows the median per configuration.

## Known limits

- The scaler is for gamepad only, without HDR or frame generation, and the game must be windowed.
- FSR 4 needs data from the game: its own upscaler, a mod or Luma.
- ally-fg (NPU frame generation) needs an XDNA 2 NPU; the Z1 Extreme does not have one.
- Next ideas: feeding the automatic upscaler with the results of `measure.ps1`.
