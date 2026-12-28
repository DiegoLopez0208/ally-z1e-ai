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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;

namespace OptiscalerClient.Views
{
    // Power and FPS limits of each game: shown in the spotlight, applied by GameLimiter while the game runs.
    public partial class MainWindow
    {
        private GameLimiter? _limiter;
        private bool _showingLimits;

        internal ILimitHardware LimitHardware { get; set; } = new AllyLimitHardware();

        private void InitializeLimits()
        {
            var pending = _componentService.Config.LimitsToRestore;
            _limiter = new GameLimiter(LimitHardware, SaveLimitsToRestore, GameProcessHelper.IsRunning, pending)
            {
                OnCharger = BatteryHelper.OnCharger,
                IsInFront = GameProcessHelper.IsInFront,
                Tuned = (game, result) => Dispatcher.UIThread.Post(() =>
                {
                    game.AutoPower = result;
                    SaveLibrary();
                    UpdateSpotlight();
                }),
                Measured = RecordGraphics,
                Log = message => DebugWindow.Log($"[Limits] {message}")
            };
            // Still there: the app or the console stopped while a game was running.
            if (pending != null) Task.Run(_limiter.Restore);
            InitializeOverlay();
            InitializeGraphics();

            Connect("CmbPowerLimit", PowerOptions, (game, value) => game.PowerLimitWatts = value);
            Connect("CmbFpsLimit", GameLimiter.FpsOptions, (game, value) => game.FpsLimit = value);
        }

        private void SaveLimitsToRestore(LimitSnapshot? limits)
        {
            _componentService.Config.LimitsToRestore = limits;
            _componentService.SaveConfiguration();
        }

        private void Connect(string name, IReadOnlyList<int?> options, Action<Game, int?> set)
        {
            if (this.FindControl<ComboBox>(name) is not { } combo) return;
            combo.SelectionChanged += (_, _) =>
            {
                if (_showingLimits || combo.SelectedIndex < 0 || _spotlightGame is not { } game) return;
                set(game, options[combo.SelectedIndex]);
                SaveLibrary();
                UpdateSpotlight(); // The automatic limit follows the FPS limit.
            };
        }

        private void ShowLimits(Game game)
        {
            _showingLimits = true;
            Show("CmbPowerLimit", LimitHardware.CanLimitPower, PowerOptions, game.PowerLimitWatts, "TxtPowerLimit", o => DescribePower(game, o));
            Show("CmbFpsLimit", LimitHardware.CanLimitFps, GameLimiter.FpsOptions, game.FpsLimit, "TxtFpsLimit", DescribeFps);
            ShowUpscaler(game);
            _showingLimits = false;

            void Show(string name, bool available, IReadOnlyList<int?> options, int? value, string label, Func<int?, string> describe)
            {
                var combo = this.FindControl<ComboBox>(name)!;
                combo.IsVisible = available;
                if (!available || combo.IsDropDownOpen) return;
                // Written again each time because the language can change.
                combo.ItemsSource = options.Select(o => o == null ? $"{GetResourceString(label, label)}: {describe(o)}" : describe(o)).ToList();
                combo.SelectedIndex = options.ToList().IndexOf(value);
            }
        }

        /// <summary>The automatic limit is only offered when the frame rate can be read.</summary>
        internal IReadOnlyList<int?> PowerOptions => field ??= LimitHardware.CanReadFps
            ? GameLimiter.PowerOptions
            : GameLimiter.PowerOptions.Where(o => o != GameLimiter.Auto).ToList();

        internal string DescribePower(Game game, int? watts) => watts == GameLimiter.Auto
            ? string.Format(GetResourceString("TxtLimitAuto", "Auto, {0} FPS"), GameLimiter.AutoTarget(game))
            : DescribeLimit(watts, "W");

        internal string DescribeFps(int? fps) => DescribeLimit(fps, "FPS");

        /// <summary>What the automatic limit achieved the last time, or nothing if it is off or the target changed.</summary>
        private string DescribeAutoResult(Game game) =>
            game is { PowerLimitWatts: GameLimiter.Auto, AutoPower: { } last } && last.TargetFps == GameLimiter.AutoTarget(game)
                ? "\n" + string.Format(GetResourceString("TxtAutoResult", "Last time: {0} FPS with a {1} W limit, on average."), $"{last.Fps:0}", $"{last.Watts:0.#}")
                : "";

        private string DescribeLimit(int? value, string unit) =>
            value is { } number ? $"{number} {unit}" : GetResourceString("TxtLimitDefault", "Default");

        /// <summary>Moves a game's power or FPS limit to the next option and saves it.</summary>
        internal void StepLimit(Game game, bool power, int step)
        {
            if (power) game.PowerLimitWatts = Next(PowerOptions, game.PowerLimitWatts, step);
            else game.FpsLimit = Next(GameLimiter.FpsOptions, game.FpsLimit, step);
            SaveLibrary();
            UpdateSpotlight();
        }

        private static int? Next(IReadOnlyList<int?> options, int? current, int step) =>
            options[Math.Clamp(options.ToList().IndexOf(current) + step, 0, options.Count - 1)];

        internal void SaveLibrary() => _persistenceService.SaveGames(_allGames);
    }
}
