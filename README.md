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

- **Handheld:** full screen, for the gamepad or touch. A plays, X optimizes, Y opens the performance history, B goes to the desktop mode. L1 and R1 change tab (all, favorites, OptiScaler) and the right stick jumps five games. Consoles start in this mode.
- **Desktop:** the full library and every setting. The **Handheld mode** button or the gamepad's View button switches.

The app remembers the last mode you chose.

## Power and FPS limits

Each game can have its own power limit (TDP, 7 to 30 W, ROG Ally only) and FPS limit (30 to 120, consoles with an AMD GPU). In handheld mode press up on the D-pad to reach them and left or right to change them; in desktop mode they are next to **Play**. PCs that are not consoles do not show them.

They apply when you start the game from this app and are undone when it closes, so keep the app open while you play. They use the ASUS and AMD drivers, without administrator rights and without touching the game.

- If you use the **Manual** mode of Armoury Crate, its custom watts cannot be read: afterwards the console returns to Manual mode, but you may have to set your watts again.
- Changing the mode in Armoury Crate while you play replaces the game's limit (with **Auto**, until its next change).

### Automatic power

Choose **Auto** as the power limit and the app looks for the lowest one that holds the game's FPS limit (60 if it has none). It reads the frame rate from the AMD driver every second: if the game slows down it raises the limit in a few seconds, and if it holds the target it lowers it little by little. If more power does not bring more frames, it stops raising it. It goes up to 30 W plugged in and 25 W on battery.

It only changes the power, not the game's graphics settings or upscaler. To check how low it can go, it lets the game drop a few frames for a moment, at most every minute or two. With frame generation, the driver may count generated frames too.

### Automatic upscaler

For games with OptiScaler installed, set **Upscaler** to **Auto** and turn on DLSS, FSR or XeSS in the game's own settings. The app looks for the best image that reaches the game's FPS limit (60 if it has none):

1. It starts with FSR 4 at Quality, or XeSS if the FSR 4 files are not installed.
2. When you close the game, it compares the average FPS with the target. If it fell short, the next session uses something lighter: Balanced, Performance and then FSR 3.
3. If fewer pixels do not give more FPS, the processor is the limit and it goes back to the better image. After some good sessions, it tries the better image again.

OptiScaler reads its settings when the game opens, so there is one change per session, and only sessions started with **Play** and at least two minutes long count. Menus count too, so play a normal session. It learns separately for each FPS target and power limit. Turning it off puts back the settings you had.

It is not offered with anti-cheat or frame generation. It does not change the game's own graphics settings, and it does not use the results of the measuring script.

### Overlay

On the console, hold **View** for half a second in any game of your library to see the FPS, the power limit in force, the battery and the time. While you hold it, move with the D-pad or the right stick to change the limits; they apply at once and are saved for that game. The app must be open, but the game can be started from anywhere.

It is an ordinary window on top: nothing is loaded into the game, so it does not affect anti-cheat. That has two consequences:

- Use the game in borderless or windowed mode. Over exclusive full screen it may not show.
- The game also receives those buttons. View may open its map, for example; the right stick usually only moves the camera.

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
- [x] TDP and FPS limit per game
- [x] Automatic power limit for a target FPS
- [x] Overlay for the gamepad
- [x] Automatic upscaler and quality
- [ ] Measure the universal scaler on the 780M

## Build

With the .NET 10 SDK: `dotnet build OptiscalerClient.csproj`. [CLAUDE.md](CLAUDE.md) describes the rest of the repository and its tests.

## License

[GPL-3.0-or-later](LICENSE). Original code © 2026 Agustín Montaña (Agustinm28) and contributors; you can support their work on [Ko-fi](https://ko-fi.com/agustinm28). The [original README](https://github.com/Optiscaler-Client/Optiscaler-Client#readme) documents the other features and the third-party credits. The power and FPS controls follow [G-Helper](https://github.com/seerge/g-helper) (GPL-3.0). Font: [Sofia Sans](assets/fonts/OFL.txt), SIL Open Font License.
