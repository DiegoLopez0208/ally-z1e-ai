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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;

namespace OptiscalerClient.Views
{
    // Automatic upscaler: GraphicsTuning chooses, GameLimiter measures the session, this writes OptiScaler.ini.
    public partial class MainWindow
    {
        private Task _graphicsWork = Task.CompletedTask;

        /// <summary>
        /// Never with anti-cheat. Not with frame generation either, because the driver would count generated
        /// frames, nor with the two mods that need a fixed upscaler.
        /// </summary>
        internal bool CanTuneGraphics(Game game) =>
            LimitHardware is { CanReadFps: true } && HasOverlay && game is
            {
                IsOptiscalerInstalled: true, HasAntiCheat: false, IsAmdNrBridgeInstalled: false, IsDlssNrOnAmdInstalled: false,
                FrameGenerationSettings: null or { Route: FrameGenerationRoute.Disabled }
            };

        internal string DescribeUpscaler(Game game) => game.GraphicsTuning is { Enabled: true }
            ? GetResourceString("TxtUpscalerAuto", "Auto")
            : GetResourceString("TxtLimitDefault", "Default");

        /// <summary>Replaces the recommended route while the automatic upscaler is on; null otherwise.</summary>
        private string? DescribeTuning(Game game)
        {
            if (game.GraphicsTuning is not { Enabled: true } tuning || !CanTuneGraphics(game)) return null;
            if (tuning.Last is not { } last) return GetResourceString("TxtUpscalerHint", "Turn on DLSS, FSR or XeSS in the game's settings. The app chooses the upscaler and its quality.");
            return string.Format(GetResourceString("TxtUpscalerResult", "Last time: {0}, {1} of {2} FPS. Next: {3}."),
                last.Choice, $"{last.Fps:0}", last.TargetFps, tuning.Next(GameLimiter.AutoTarget(game), game.PowerLimitWatts));
        }

        private void InitializeGraphics()
        {
            if (this.FindControl<ComboBox>("CmbUpscaler") is not { } combo) return;
            combo.SelectionChanged += (_, _) =>
            {
                if (!_showingLimits && combo.SelectedIndex >= 0 && _spotlightGame is { } game) SetAutoUpscaler(game, combo.SelectedIndex == 1);
            };
        }

        /// <summary>Called inside ShowLimits, which ignores the selection changes this causes.</summary>
        private void ShowUpscaler(Game game)
        {
            var combo = this.FindControl<ComboBox>("CmbUpscaler")!;
            combo.IsVisible = CanTuneGraphics(game);
            if (!combo.IsVisible || combo.IsDropDownOpen) return;
            var label = GetResourceString("TxtUpscaler", "Upscaler");
            combo.ItemsSource = new[] { $"{label}: {GetResourceString("TxtLimitDefault", "Default")}", $"{label}: {GetResourceString("TxtUpscalerAuto", "Auto")}" };
            combo.SelectedIndex = game.GraphicsTuning is { Enabled: true } ? 1 : 0;
        }

        internal async void SetAutoUpscaler(Game game, bool on)
        {
            if ((game.GraphicsTuning?.Enabled ?? false) == on) return;
            (game.GraphicsTuning ??= new GraphicsTuning()).Enabled = on;
            SaveLibrary();
            UpdateSpotlight();
            if (!on && !await QueueGraphics(game, RestoreGraphics)) ShowSecondaryToast(GetResourceString("TxtUpscalerFailed", "Could not change OptiScaler.ini."));
        }

        /// <summary>Before the game opens. The game can start even if this fails.</summary>
        private async Task PrepareGraphicsAsync(Game game)
        {
            if (game.GraphicsTuning is not { Enabled: true } || !CanTuneGraphics(game)) return;
            if (!await QueueGraphics(game, ApplyGraphics)) ShowSecondaryToast(GetResourceString("TxtUpscalerFailed", "Could not change OptiScaler.ini."));
        }

        // One at a time and in order: turning it off and playing can come one right after the other.
        private async Task<bool> QueueGraphics(Game game, Action<Game> work)
        {
            var before = _graphicsWork;
            var task = Task.Run(async () =>
            {
                await before.ConfigureAwait(false);
                try { work(game); return true; }
                catch (Exception ex) { DebugWindow.Log($"[Upscaler] {game.Name}: {ex.Message}"); return false; }
            });
            _graphicsWork = task;
            var done = await task;
            SaveLibrary();
            UpdateSpotlight();
            return done;
        }

        private static void ApplyGraphics(Game game)
        {
            if (game.GraphicsTuning is not { Enabled: true } || GameProcessHelper.IsRunning(game)) return;
            AppServices.Installations.ApplyTunedGraphics(game, GameLimiter.AutoTarget(game));
        }

        private static void RestoreGraphics(Game game)
        {
            if (game.GraphicsTuning is { Enabled: false }) AppServices.Installations.RestoreTunedGraphics(game);
        }

        private void RecordGraphics(Game game, SessionResult session) => Dispatcher.UIThread.Post(() =>
        {
            game.GraphicsTuning?.Record(session.Choice, session.TargetFps, session.PowerLimitWatts, session.Fps);
            SaveLibrary();
            UpdateSpotlight();
        });
    }
}
