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
                Log = message => DebugWindow.Log($"[Limits] {message}")
            };
            // Still there: the app or the console stopped while a game was running.
            if (pending != null) Task.Run(_limiter.Restore);

            Connect("CmbPowerLimit", GameLimiter.PowerOptions, (game, value) => game.PowerLimitWatts = value);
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
            };
        }

        private void ShowLimits(Game game)
        {
            _showingLimits = true;
            Show("CmbPowerLimit", LimitHardware.CanLimitPower, GameLimiter.PowerOptions, game.PowerLimitWatts, "TxtPowerLimit", "W");
            Show("CmbFpsLimit", LimitHardware.CanLimitFps, GameLimiter.FpsOptions, game.FpsLimit, "TxtFpsLimit", "FPS");
            _showingLimits = false;

            void Show(string name, bool available, IReadOnlyList<int?> options, int? value, string label, string unit)
            {
                var combo = this.FindControl<ComboBox>(name)!;
                combo.IsVisible = available;
                if (!available || combo.IsDropDownOpen) return;
                // Written again each time because the language can change.
                combo.ItemsSource = options.Select(o => o == null ? $"{GetResourceString(label, label)}: {DescribeLimit(o, unit)}" : DescribeLimit(o, unit)).ToList();
                combo.SelectedIndex = options.ToList().IndexOf(value);
            }
        }

        internal string DescribeLimit(int? value, string unit) =>
            value is { } number ? $"{number} {unit}" : GetResourceString("TxtLimitDefault", "Default");

        internal void SaveLibrary() => _persistenceService.SaveGames(_allGames);
    }
}
