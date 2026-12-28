using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using OptiscalerClient.Helpers;
using OptiscalerClient.Views.Controls;

namespace OptiscalerClient.Views
{
    /// <summary>Shows what tools/bench/measure.ps1 measured, and the best configuration per game.</summary>
    public partial class MeasurementHistoryWindow : DialogWindowBase, IGamepadInputHost
    {
        public sealed record Row(string Name, string Fps, string Real, string Low, string Watts, int Runs);
        public sealed record Card(string Game, string Conditions, IReadOnlyList<Row> Rows, string Verdict, bool FewRuns)
        {
            public bool HasVerdict => Verdict.Length > 0;
        }

        // Only the Windows release bundles the script (see release.yml).
        private static string MeasureScript => Path.Combine(AppContext.BaseDirectory, "measure", "Measure.cmd");

        private readonly string _folder;
        private GamepadDialogNavigationHelper? _gamepadHelper;

        GamepadHelperBase? IGamepadInputHost.GamepadHelper => _gamepadHelper;

        public MeasurementHistoryWindow() : this(null) { }

        public MeasurementHistoryWindow(Window? owner, string? folder = null)
        {
            AvaloniaXamlLoader.Load(this);
            _folder = folder ?? MeasurementHistory.DefaultFolder;
            WindowScreenFitHelper.FitToScreen(this);
            Opened += (_, _) =>
            {
                var root = this.FindControl<Panel>("RootPanel")!;
                AnimationHelper.SetupPanelTransition(root);
                root.Opacity = 1;
                _gamepadHelper ??= new GamepadDialogNavigationHelper(this, this.FindControl<ScrollViewer>("MainScrollViewer"));
                this.FindControl<WindowChrome>("Chrome")?.Behavior?.AttachGamepadBack(_gamepadHelper);
            };
            Closed += (_, _) =>
            {
                _gamepadHelper?.Dispose();
                _gamepadHelper = null;
            };
            InitializeDialogBehavior(owner, centerOnOwner: owner != null);
            this.FindControl<Button>("BtnMeasure")!.IsVisible = File.Exists(MeasureScript);
            LoadHistory();
        }

        private void LoadHistory()
        {
            IReadOnlyList<MeasuredGame> games = [];
            try { games = MeasurementHistory.Load(_folder); }
            catch (Exception ex) { DebugWindow.Log($"[History] Could not read measurements: {ex.Message}"); }

            this.FindControl<ItemsControl>("LstGames")!.ItemsSource = games.Select(ToCard).ToList();
            this.FindControl<TextBlock>("TxtEmpty")!.IsVisible = games.Count == 0;
        }

        private Card ToCard(MeasuredGame game) => new(
            game.Game,
            game.Conditions,
            game.Configs.Select(c => new Row(c.Name, $"{c.Fps:0.0}", $"{c.RealFps:0.0}", $"{c.Low:0.0}", c.Watts is { } w ? $"{w:0.0}" : "–", c.Runs)).ToList(),
            game.Best is { } best ? string.Format(GetResourceString("TxtHistBest", "Best performance: {0}"), best.Name) : "",
            game.Configs.Any(c => c.Runs < 3));

        private void BtnRefresh_Click(object? sender, RoutedEventArgs e) => LoadHistory();

        private void BtnMeasure_Click(object? sender, RoutedEventArgs e) => Launch(MeasureScript);

        private void BtnFolder_Click(object? sender, RoutedEventArgs e)
        {
            try { Directory.CreateDirectory(_folder); }
            catch (Exception ex) { DebugWindow.Log($"[History] Could not create the folder: {ex.Message}"); return; }
            Launch(_folder);
        }

        private static void Launch(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { DebugWindow.Log($"[History] Could not open {path}: {ex.Message}"); }
        }

        private static string GetResourceString(string key, string fallback) =>
            Application.Current?.TryFindResource(key, out var res) == true && res is string str ? str : fallback;
    }
}
