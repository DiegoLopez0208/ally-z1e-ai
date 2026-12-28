# Ally Z1E AI

[Español](README.es.md)

A game launcher for the **ROG Ally with the Ryzen Z1 Extreme** (Radeon 780M) that also tunes each game. It lists the games you have in Steam, Epic, GOG, Xbox and others, starts them, recommends an upscaler for each one and shows the performance you measured. It started as a fork of [OptiScaler Client](https://github.com/Optiscaler-Client/Optiscaler-Client) 1.1.0 and uses [OptiScaler](https://github.com/optiscaler/OptiScaler).

> Personal project at an early stage. Not affiliated with OptiScaler, OptiScaler Client, ASUS or AMD.

## Install

1. Download `AllyZ1EAI-Installer.exe` from [Releases](https://github.com/DiegoLopez0208/ally-z1e-ai/releases/latest).
2. Run it. It does not ask for administrator rights. It is not signed, so SmartScreen may warn you: **More info → Run anyway**.

New versions download by themselves and install the next time you open the app.

**Do not use OptiScaler in games with anti-cheat:** it injects a DLL and can get you banned.

## Two modes

- **Handheld:** full screen, for the gamepad or touch. A plays, X optimizes, Y opens the performance history, B goes to the desktop mode. Consoles start in this mode.
- **Desktop:** the full library and every setting. The **Handheld mode** button or the gamepad's View button switches.

The app remembers the last mode you chose.

## Games without FSR, DLSS or XeSS

Each game shows its **recommended route**. When there is nothing OptiScaler can replace, it offers the [universal scaler](escalador/README.md): it enlarges the game with AI from the outside, without touching its files.

## Measure performance

1. Unplug the console and set the TDP in Armoury Crate.
2. With the game open, go to **Performance history → New measurement** and fill in the details.
3. Go back to the game and always repeat the same path.

It measures 30 seconds and adds a row to `Documents\AllyZ1E-mediciones\resumen.csv`. Do 3 runs per technology: the history shows the median.

- **Real FPS** are the frames the game renders. With frame generation they are the displayed frames divided by the factor (2x); with the universal scaler they are measured.
- **Best performance** compares real FPS and, on a tie, watts. It does not judge image quality.
- Watts are for the whole console, screen included.

Without the app: `measure-fps.zip`, in the same release.

## What this fork changes

- Launcher with handheld and desktop modes.
- Recognizes the Radeon 740M/760M/780M for the FSR 4 SDK INT8 builds.
- Recommends OptiScaler, Luma, a mod or the universal scaler for each game.
- Performance history measured on your own console.
- Own installer and automatic updates (Velopack). Published for Windows only.
- Data in `%AppData%\AllyZ1EAI`, separate from the original app.

## Plan

- [ ] Measure native, FSR 3, FSR 4 INT8 and XeFG at 15 W and 25 W
- [ ] TDP and FPS limit per game
- [ ] Optimizer that finds the lowest power draw for a target FPS
- [ ] Measure the universal scaler on the 780M
- [ ] Gamepad overlay

## Build

With the .NET 10 SDK: `dotnet build OptiscalerClient.csproj`. [CLAUDE.md](CLAUDE.md) describes the rest of the repository and its tests.

## License

[GPL-3.0-or-later](LICENSE). Original code © 2026 Agustín Montaña (Agustinm28) and contributors; you can support their work on [Ko-fi](https://ko-fi.com/agustinm28). The [original README](https://github.com/Optiscaler-Client/Optiscaler-Client#readme) documents the other features and the third-party credits. Font: [Sofia Sans](assets/fonts/OFL.txt), SIL Open Font License.
