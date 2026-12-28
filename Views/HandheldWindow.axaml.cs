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
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Views.Controls;

namespace OptiscalerClient.Views
{
    /// <summary>
    /// Full-screen launcher for the console: a shelf of covers driven by gamepad or touch. It shows and
    /// starts games through the main window, which stays hidden and keeps owning the library.
    /// </summary>
    public partial class HandheldWindow : Window, IGamepadInputHost
    {
        private readonly MainWindow? _main;
        private readonly ListBox _shelf;
        private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(20) };
        private GamepadDialogNavigationHelper? _gamepadHelper;

        GamepadHelperBase? IGamepadInputHost.GamepadHelper => _gamepadHelper;

        public HandheldWindow() : this(null) { }

        public HandheldWindow(MainWindow? main)
        {
            AvaloniaXamlLoader.Load(this);
            _main = main;
            _shelf = this.FindControl<ListBox>("LstShelf")!;
            _shelf.SelectionChanged += (_, _) => ShowSelected();
            _shelf.Tapped += Shelf_Tapped;
            this.FindControl<GameBackdrop>("Backdrop")!.LogoChanged += logo => ShowTitle(logo, true);
            KeyDown += (_, e) => e.Handled = HandleKey(e.Key);
            _clock.Tick += (_, _) => UpdateStatus();
            Opened += (_, _) =>
            {
                _gamepadHelper ??= new GamepadDialogNavigationHelper(this, null) { CustomNavigationHandler = HandleGamepad };
                _clock.Start();
            };
            Closed += (_, _) =>
            {
                _clock.Stop();
                _gamepadHelper?.Dispose();
                _gamepadHelper = null;
            };
            // Coming back from a game: it may have new measurements and is now the most recent one.
            Activated += (_, _) => Reload();
            UpdateStatus();
            Reload();
        }

        private Game? Selected => _shelf.SelectedItem as Game;

        private void Reload()
        {
            if (_main == null) return;
            var selected = Selected;
            var library = _main.HandheldLibrary();
            ShowTabs(library);
            var games = library.Where(_tab.Shows).ToList();
            _shelf.ItemsSource = games;
            _shelf.SelectedItem = selected != null && games.Contains(selected) ? selected : games.FirstOrDefault();
            ShowSelected();
        }

        private void ShowSelected()
        {
            this.FindControl<Grid>("PnlGame")!.IsVisible = Selected != null;
            if (Selected is not { } game || _main == null) return;
            if (this.FindControl<Grid>("PnlGame")!.DataContext != game)
            {
                this.FindControl<Grid>("PnlGame")!.DataContext = game;
                ShowTitle(null, false); // Until its logo is ready: nothing, rather than the name for an instant.
            }
            this.FindControl<GameBackdrop>("Backdrop")!.Show(game, _main.GameMetadata, _main.AnimationsEnabled);
            var info = _main.DescribeGame(game);
            this.FindControl<TextBlock>("TxtRoute")!.Text = info.Route;
            this.FindControl<Button>("BtnPlay")!.IsVisible = info.CanPlay;
            ShowLimits();
            this.FindControl<Grid>("PnlResult")!.IsVisible = info.Best != null;
            this.FindControl<Border>("PnlTuning")!.IsVisible = info.Best != null || LimitRows().Length > 0;
            if (info.Best is not { } best) return;
            this.FindControl<TextBlock>("TxtFps")!.Text = $"{best.Config.RealFps:0}";
            this.FindControl<TextBlock>("TxtConfig")!.Text = best.Config.Describe();
            this.FindControl<TextBlock>("TxtConditions")!.Text = best.Conditions;
        }

        private void ShowTitle(Avalonia.Media.IImage? logo, bool ready)
        {
            this.FindControl<Image>("ImgLogo")!.Source = logo;
            this.FindControl<TextBlock>("TxtTitle")!.IsVisible = ready && logo == null;
        }

        // ── Tabs ────────────────────────────────────────────────────────────────

        private sealed record Tab(string Key, string Text, Func<Game, bool> Shows);

        private static readonly Tab[] Tabs =
        [
            new("TxtTabAll", "All", _ => true),
            new("TxtTabFavorites", "Favorites", game => game.IsFavorite),
            new("", "OptiScaler", game => game.IsOptiscalerInstalled),
        ];

        private Tab _tab = Tabs[0];
        private Tab[] _visibleTabs = [];

        /// <summary>Only tabs with games in them; with a single one there is nothing to choose.</summary>
        private void ShowTabs(IReadOnlyCollection<Game> library)
        {
            _visibleTabs = Tabs.Where(tab => tab == Tabs[0] || library.Any(tab.Shows)).ToArray();
            if (!_visibleTabs.Contains(_tab)) _tab = Tabs[0];
            this.FindControl<StackPanel>("PnlTabs")!.IsVisible = _visibleTabs.Length > 1;
            var panel = this.FindControl<StackPanel>("PnlTabButtons")!;
            panel.Children.Clear();
            foreach (var tab in _visibleTabs)
            {
                var button = new Button { Content = tab.Key == "" ? tab.Text : _main!.GetResourceString(tab.Key, tab.Text) };
                button.Classes.Add("Tab");
                button.Classes.Set("Active", tab == _tab);
                button.Click += (_, _) => OpenTab(tab);
                panel.Children.Add(button);
            }
        }

        private void OpenTab(Tab tab)
        {
            _tab = tab;
            _row = 0;
            Reload();
            if (_shelf.SelectedIndex >= 0) _shelf.ScrollIntoView(_shelf.SelectedIndex);
        }

        private void NextTab(int step) =>
            OpenTab(_visibleTabs[(Array.IndexOf(_visibleTabs, _tab) + step + _visibleTabs.Length) % _visibleTabs.Length]);

        private void UpdateStatus()
        {
            var battery = BatteryHelper.Percent();
            this.FindControl<TextBlock>("TxtStatus")!.Text = battery is { } percent ? $"{percent}%   {DateTime.Now:t}" : $"{DateTime.Now:t}";
        }

        private void Move(int step)
        {
            if (_shelf.ItemCount == 0) return;
            _shelf.SelectedIndex = Math.Clamp(_shelf.SelectedIndex + step, 0, _shelf.ItemCount - 1);
            _shelf.ScrollIntoView(_shelf.SelectedIndex);
        }

        // ── Limits, beside the title ─────────────────────────────────────────────

        // 0 is the shelf; the limits go up from it.
        private int _row;

        private Border[] LimitRows() => new[] { "RowFpsLimit", "RowPower", "RowUpscaler" }
            .Select(name => this.FindControl<Border>(name)!).Where(row => row.IsVisible).ToArray();

        private void ShowLimits()
        {
            if (_main == null || Selected is not { } game) return;
            this.FindControl<Border>("RowPower")!.IsVisible = _main.LimitHardware.CanLimitPower;
            this.FindControl<Border>("RowFpsLimit")!.IsVisible = _main.LimitHardware.CanLimitFps;
            this.FindControl<Border>("RowUpscaler")!.IsVisible = _main.CanTuneGraphics(game);
            this.FindControl<TextBlock>("TxtUpscalerMode")!.Text = _main.DescribeUpscaler(game);
            this.FindControl<TextBlock>("TxtPower")!.Text = _main.DescribePower(game, game.PowerLimitWatts);
            this.FindControl<TextBlock>("TxtFpsLimit")!.Text = _main.DescribeFps(game.FpsLimit);
            ChangeRow(0); // Not every game has all the rows.
        }

        private void ChangeRow(int step)
        {
            var rows = LimitRows();
            _row = Math.Clamp(_row + step, 0, rows.Length);
            for (var i = 0; i < rows.Length; i++) rows[i].Classes.Set("Active", i == _row - 1);
        }

        private void Sideways(int step)
        {
            var rows = LimitRows();
            if (_row == 0 || _row > rows.Length) Move(step);
            else ChangeLimit(rows[_row - 1].Name!["Row".Length..], step);
        }

        private void ChangeLimit(string row, int step)
        {
            if (_main == null || Selected is not { } game) return;
            if (row == "Upscaler") _main.SetAutoUpscaler(game, step > 0);
            else _main.StepLimit(game, row == "Power", step);
            ShowSelected();
        }

        private void BtnLimit_Click(object? sender, RoutedEventArgs e)
        {
            var name = ((Button)sender!).Name!;
            ChangeLimit(name["Btn".Length..^4], name.EndsWith("More") ? +1 : -1);
        }

        /// <summary>Always reports the button as handled: nothing here uses the dialog's Tab navigation.</summary>
        internal bool HandleGamepad(GamepadButton button)
        {
            // The pad keeps reporting while a game is in front: never react to buttons meant for it.
            if (!IsActive) return true;
            switch (button)
            {
                case GamepadButton.DPadLeft or GamepadButton.ThumbLeftLeft: Sideways(-1); break;
                case GamepadButton.DPadRight or GamepadButton.ThumbLeftRight: Sideways(+1); break;
                case GamepadButton.DPadUp or GamepadButton.ThumbLeftUp: ChangeRow(+1); break;
                case GamepadButton.DPadDown or GamepadButton.ThumbLeftDown: ChangeRow(-1); break;
                case GamepadButton.ThumbRightLeft: Move(-5); break;
                case GamepadButton.ThumbRightRight: Move(+5); break;
                case GamepadButton.L1: NextTab(-1); break;
                case GamepadButton.R1: NextTab(+1); break;
                case GamepadButton.A: Play(); break;
                case GamepadButton.X: Optimize(); break;
                case GamepadButton.Y: OpenHistory(); break;
                case GamepadButton.B or GamepadButton.Back: Close(); break;
            }
            return true;
        }

        private bool HandleKey(Key key)
        {
            switch (key)
            {
                case Key.Left: Sideways(-1); return true;
                case Key.Right: Sideways(+1); return true;
                case Key.Up: ChangeRow(+1); return true;
                case Key.Down: ChangeRow(-1); return true;
                case Key.Enter: Play(); return true;
                case Key.Escape: Close(); return true;
                default: return false;
            }
        }

        // First tap selects, a second tap on the same cover plays it.
        private Game? _lastTapped;

        private void Shelf_Tapped(object? sender, TappedEventArgs e)
        {
            if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not Game game) return;
            if (_lastTapped == game) Play();
            _lastTapped = game;
        }

        private DateTime _playAgainAt;

        private async void Play()
        {
            // The window stays put: the game opens over it and closing the game brings it back.
            // Loading takes a while, so extra presses must not start the game again.
            if (Selected is not { } game || _main == null || DateTime.UtcNow < _playAgainAt) return;
            _playAgainAt = DateTime.UtcNow.AddSeconds(10);
            var started = await _main.TryPlayAsync(game);
            if (!started) _playAgainAt = default;
            this.FindControl<TextBlock>("TxtRoute")!.Text = started
                ? string.Format(_main.GetResourceString("TxtPlayStarting", "Starting {0}…"), game.Name) + (_main.HasOverlay ? "\n" + _main.GetResourceString("TxtOverlayHint", "While you play, hold View to see the FPS and change the limits.") : "")
                : string.Format(_main.GetResourceString("TxtPlayFailed", "Could not start {0}."), game.Name);
        }

        private async void Optimize()
        {
            if (Selected is not { } game || _main == null) return;
            await _main.ManageGameAsync(this, game);
            Reload();
        }

        private async void OpenHistory()
        {
            try { await new MeasurementHistoryWindow(this).ShowDialog(this); }
            catch (Exception ex) { DebugWindow.Log($"[Handheld] {ex.Message}"); }
        }

        private void BtnPlay_Click(object? sender, RoutedEventArgs e) => Play();
        private void BtnOptimize_Click(object? sender, RoutedEventArgs e) => Optimize();
        private void BtnHistory_Click(object? sender, RoutedEventArgs e) => OpenHistory();
        private void BtnDesktop_Click(object? sender, RoutedEventArgs e) => Close();
    }
}
