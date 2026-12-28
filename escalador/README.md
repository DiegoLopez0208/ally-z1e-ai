# Universal scaler

Enlarges a game window to full screen with a small neural network. It is meant for games without FSR, DLSS or XeSS. It captures the window from the outside: it injects no DLL and changes no files.

## Use

1. Set the game to **windowed mode at 1280x720**. It does not work in full screen.
2. Open `z1e-escalador.exe`. It stays in the system tray.
3. With the game in front, hold **View + R3** for half a second, or press `Ctrl+Alt+U`. Do the same to turn it off.

The tray icon lets you choose the mode. `Ctrl+Alt+C` compares: left without AI, right with AI.

## Limits

- **Meant for playing with a gamepad.** The mouse and the touch screen still point at the small window.
- It scales the finished image, interface included. FSR 4 inside the game has motion data that this scaler does not, so prefer it when available.
- It adds some latency. It does not generate frames.
- No HDR.
- It does not touch the game, but no anti-cheat promises to accept overlay programs.

## Cost

GPU milliseconds per frame, from 1280x720 to 1920x1080 (`Measure-scaler.cmd` measures your own machine):

| Mode | Radeon Vega 7 (Ryzen 5 5600H) | RTX 3060 Laptop |
|---|---|---|
| Bilinear | 0.34 | 0.05 |
| Fast AI | 4.21 | 0.62 |
| Quality AI | 10.41 | 2.29 |

The Radeon 780M has not been measured yet.

## Quality

PSNR in dB and SSIM of the luma, over 20 film frames that the network never saw (`entrenamiento/comparar.py`). Higher is better:

| Method | x1.5 (720p to 1080p) | x2 |
|---|---|---|
| Bilinear | 37.22 / 0.9713 | 34.66 |
| Bicubic | 38.97 / 0.9796 | 36.06 |
| FSR 1, EASU only | 38.57 / 0.9780 | 35.93 |
| FSR 1 with sharpening (RCAS) | 36.84 / 0.9729 | 35.30 |
| Fast AI | 41.17 / 0.9855 | 38.13 |
| Quality AI | 41.70 / 0.9866 | 38.99 |

Read it with care: the frames come from animated films, not games, and were shrunk the same way as the training ones, which favors the network. PSNR also penalizes sharpening, even when it looks good. FSR 1 is our own port of AMD's published shader.

## Train

The weights in `modelos/` come from `entrenamiento/entrenar.py`, with 139 frames from [Sintel](https://durian.blender.org), [Big Buck Bunny](https://peach.blender.org) and [Elephants Dream](https://orange.blender.org) (© Blender Foundation, CC BY), downloaded from [media.xiph.org](https://media.xiph.org).

## Build

`cargo build --release`. Tests run with `cargo test`; `cargo test -- --include-ignored` adds a real capture, which needs a desktop.
