// OptiScaler Client - A frontend for managing OptiScaler installations
// Copyright (C) 2026 Agustín Montaña (Agustinm28)
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;

namespace OptiscalerClient.Views
{
    // Overlay: visible while View is held in a game. Games keep receiving the gamepad, and blocking it would
    // mean getting into them, so it uses a hold and the inputs that do the least there.
    public partial class MainWindow
    {
        private readonly DispatcherTimer _overlayHold = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _applyLimits = new() { Interval = TimeSpan.FromMilliseconds(600) };
        private IGamepadDetectionService? _overlayGamepad;
        private OverlayWindow? _overlay;
        private Game? _applyLimitsTo;
        private Task _applying = Task.CompletedTask;

        internal Func<Game?>? GameInFront { get; set; }
        internal int? CurrentWatts => _limiter?.CurrentWatts;
        internal bool HasOverlay => LimitHardware.CanLimitPower || LimitHardware.CanLimitFps;

        internal void InitializeOverlay()
        {
            GameInFront ??= () => GameProcessHelper.InFront(_allGames);
            _overlayHold.Tick += (_, _) => ShowOverlay();
            _applyLimits.Tick += (_, _) => ApplyLimits();
            if (!OperatingSystem.IsWindows() || !HasOverlay) return;
            _overlayGamepad = new WindowsGamepadDetectionService();
            _overlayGamepad.GamepadInputReceived += (_, e) => Dispatcher.UIThread.Post(() => HandleOverlayGamepad(e.Button, e.IsPressed));
            _overlayGamepad.GamepadConnectionChanged += (_, connected) => Dispatcher.UIThread.Post(() => { if (!connected) HideOverlay(); });
            _overlayGamepad.StartListening();
        }

        internal void DisposeOverlay()
        {
            _overlayGamepad?.StopListening();
            _applyLimits.Stop();
            HideOverlay();
        }

        internal void HandleOverlayGamepad(GamepadButton button, bool pressed)
        {
            if (button == GamepadButton.Back)
            {
                if (pressed) _overlayHold.Start();
                else HideOverlay();
            }
            else if (pressed) _overlay?.HandleGamepad(button);
        }

        private void ShowOverlay()
        {
            _overlayHold.Stop();
            if (_overlay != null || GameInFront?.Invoke() is not { } game) return;
            _overlay = new OverlayWindow(this, game);
            _overlay.Show();
        }

        private void HideOverlay()
        {
            _overlayHold.Stop();
            _overlay?.Close();
            _overlay = null;
        }

        /// <summary>Waits for the last of several quick changes: going back to the console's own power takes a second.</summary>
        internal void ApplyLimitsSoon(Game game)
        {
            _applyLimitsTo = game;
            _applyLimits.Stop();
            _applyLimits.Start();
        }

        private async void ApplyLimits()
        {
            _applyLimits.Stop();
            if (_applyLimitsTo is not { } game) return;
            var accepted = true;
            // One after another, so that the last change is the one that stays.
            var before = _applying;
            _applying = Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                try { accepted = _limiter!.Start(game); }
                catch (Exception ex) { DebugWindow.Log($"[Limits] {ex.Message}"); }
            });
            await _applying;
            if (!accepted) ShowSecondaryToast(GetResourceString("TxtLimitsFailed", "The console refused the power or FPS limit."));
        }
    }
}
