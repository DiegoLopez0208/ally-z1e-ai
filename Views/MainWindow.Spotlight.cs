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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;
using OptiscalerClient.Views.Controls;

namespace OptiscalerClient.Views
{
    // Spotlight above the library: the selected game, how to upscale it and its best measured result.
    public partial class MainWindow
    {
        // Below this height the library would not fit a full row of covers.
        private const double SpotlightMinHeight = 640;

        private readonly CompatibilityListService _spotlightCompatibility = new();
        private IReadOnlyList<MeasuredGame> _measurements = [];
        private Game? _spotlightGame;

        private void InitializeSpotlight()
        {
            InitializeLimits();
            if (this.FindControl<GameBackdrop>("Backdrop") is { } backdrop) backdrop.LogoChanged += logo => ShowSpotlightTitle(logo, true);
            foreach (var list in new[] { _lstGames, _lstGamesGrid })
                if (list != null) list.SelectionChanged += Spotlight_SelectionChanged;
            _games.CollectionChanged += (_, _) => UpdateSpotlight();
            // Measurements are taken outside the app: pick them up when the user comes back.
            Activated += (_, _) => { LoadMeasurements(); UpdateSpotlight(); };
            SizeChanged += (_, _) => UpdateSpotlight();
            LoadMeasurements();
            UpdateSpotlight();
        }

        private void LoadMeasurements()
        {
            try { _measurements = MeasurementHistory.Load(MeasurementHistory.DefaultFolder); }
            catch (Exception ex) { DebugWindow.Log($"[Spotlight] Could not read measurements: {ex.Message}"); }
        }

        private void Spotlight_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            // Refreshing the lists clears the selection: keep showing the same game then.
            if (sender is not SelectingItemsControl { SelectedItem: Game game }) return;
            _spotlightGame = game;
            UpdateSpotlight();
        }

        private void UpdateSpotlight()
        {
            if (this.FindControl<Border>("PnlSpotlight") is not { } panel) return;
            if (_spotlightGame == null || !_games.Contains(_spotlightGame)) _spotlightGame = _games.MaxBy(g => g.LastPlayed ?? DateTime.MinValue);
            panel.IsVisible = _spotlightGame != null && !_isEditMode && Bounds.Height >= SpotlightMinHeight;
            this.FindControl<Panel>("PnlBackdrop")!.IsVisible = panel.IsVisible;
            if (_spotlightGame is not { } game) return;

            if (panel.DataContext != game) ShowSpotlightTitle(null, false);
            if (panel.IsVisible) this.FindControl<GameBackdrop>("Backdrop")!.Show(game, _metadataService, AnimationsEnabled);
            // Same instance after an install: reset the context so the bindings read it again.
            panel.DataContext = null;
            panel.DataContext = game;

            var info = DescribeGame(game);
            this.FindControl<TextBlock>("TxtSpotlightRoute")!.Text = info.Route;
            this.FindControl<Button>("BtnSpotlightPlay")!.IsVisible = info.CanPlay;
            this.FindControl<Button>("BtnSpotlightScaler")!.IsVisible = info.CanOpenScaler;
            ShowLimits(game);
            this.FindControl<Panel>("PnlSpotlightResult")!.IsVisible = info.Best != null;
            if (info.Best is not { } result) return;
            this.FindControl<TextBlock>("TxtSpotlightFps")!.Text = $"{result.Config.RealFps:0}";
            this.FindControl<TextBlock>("TxtSpotlightConfig")!.Text = result.Config.Describe();
            this.FindControl<TextBlock>("TxtSpotlightConditions")!.Text = result.Conditions;
        }

        internal GameMetadataService GameMetadata => _metadataService;

        internal bool AnimationsEnabled => _componentService.Config.AnimationsEnabled;

        private void ShowSpotlightTitle(Avalonia.Media.IImage? logo, bool ready)
        {
            this.FindControl<Image>("ImgSpotlightLogo")!.Source = logo;
            this.FindControl<TextBlock>("TxtSpotlightTitle")!.IsVisible = ready && logo == null;
        }

        internal sealed record GameSummary(string Route, bool CanPlay, bool CanOpenScaler, (MeasuredConfig Config, string Conditions)? Best);

        /// <summary>What the desktop spotlight and the handheld launcher show about a game.</summary>
        internal GameSummary DescribeGame(Game game)
        {
            _spotlightCompatibility.TryGetForGame(game.Name, out var entry);
            var route = UpscaleRouteHelper.Recommend(game, entry, game.HasAntiCheat);
            return new GameSummary(
                (DescribeTuning(game) ?? ManageGameWindow.DescribeRoute(route)) + DescribeAutoResult(game),
                GameLaunchHelper.Resolve(game, GameLaunchHelper.EpicManifests) != null,
                ManageGameWindow.CanOpenScaler(route),
                BestMeasurement(_measurements, game));
        }

        /// <summary>The fastest configuration measured for the game, matched by executable name.</summary>
        internal static (MeasuredConfig Config, string Conditions)? BestMeasurement(IReadOnlyList<MeasuredGame> measurements, Game game)
        {
            var exe = Path.GetFileNameWithoutExtension(game.ExecutablePath);
            if (string.IsNullOrEmpty(exe)) return null;
            return measurements
                .Where(m => string.Equals(m.Game, exe, StringComparison.OrdinalIgnoreCase) && m.Configs.Count > 0)
                .Select(m => ((MeasuredConfig, string)?)(m.Best ?? m.Configs[0], m.Conditions))
                .OrderByDescending(m => m!.Value.Item1.RealFps)
                .FirstOrDefault();
        }

        /// <summary>Starts the selected game and gets out of its way.</summary>
        public async void PlaySpotlightGame()
        {
            if (!_isEditMode && _spotlightGame is { } game && await TryPlayAsync(game)) WindowState = Avalonia.Controls.WindowState.Minimized;
        }

        internal async Task<bool> TryPlayAsync(Game game)
        {
            if (GameLaunchHelper.Resolve(game, GameLaunchHelper.EpicManifests) is not { } target) return false;
            try
            {
                await PrepareGraphicsAsync(game);
                // Before the game: some only read the driver's FPS cap when they open.
                if (!await Task.Run(() => _limiter!.Start(game)))
                    ShowSecondaryToast(GetResourceString("TxtLimitsFailed", "The console refused the power or FPS limit."));
                Process.Start(new ProcessStartInfo(target)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.IsPathRooted(target) ? Path.GetDirectoryName(target) : ""
                })?.Dispose();
            }
            catch (Exception ex)
            {
                _ = Task.Run(() => _limiter!.Stop());
                DebugWindow.Log($"[Launcher] Could not start {game.Name}: {ex.Message}");
                ShowSecondaryToast(string.Format(GetResourceString("TxtPlayFailed", "Could not start {0}."), game.Name));
                return false;
            }
            game.LastPlayed = DateTime.UtcNow;
            _persistenceService.SaveGames(_allGames);
            return true;
        }

        // ── Handheld mode ───────────────────────────────────────────────────────

        private HandheldWindow? _handheld;

        /// <summary>Visible games, most recently played first.</summary>
        internal List<Game> HandheldLibrary()
        {
            LoadMeasurements();
            return _allGames.Where(g => !g.IsHidden).OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ToList();
        }

        /// <summary>Follows the last choice; until there is one, consoles start in handheld mode.</summary>
        private void OpenHandheldOnStartup()
        {
            if (_componentService.Config.HandheldMode ?? HandheldHelper.IsThisDevice()) OpenHandheld(remember: false);
        }

        internal void OpenHandheld(bool remember = true)
        {
            if (_handheld != null || _allGames.Count == 0) return;
            if (remember) RememberHandheldMode(true);
            _handheld = new HandheldWindow(this);
            _handheld.Closed += (_, _) =>
            {
                _handheld = null;
                if (_windowLifetimeCts.IsCancellationRequested) return;
                RememberHandheldMode(false);
                Show();
                Activate();
                UpdateSpotlight();
            };
            _handheld.Show();
            Hide();
        }

        private void RememberHandheldMode(bool on)
        {
            _componentService.Config.HandheldMode = on;
            _componentService.SaveConfiguration();
        }

        private void BtnHandheld_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => OpenHandheld();

        internal void BtnSpotlightPlay_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => PlaySpotlightGame();

        internal void BtnSpotlightScaler_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ManageGameWindow.OpenScaler();
    }
}
