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
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;

namespace OptiscalerClient.Views
{
    /// <summary>
    /// Frame rate and limits over a running game. An ordinary window that never takes the focus: nothing is
    /// loaded into the game, so it is safe with anti-cheat but cannot show over exclusive full screen.
    /// </summary>
    public partial class OverlayWindow : Window
    {
        private const int EdgeMargin = 24;

        private readonly MainWindow? _main;
        private readonly Game? _game;
        private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private int _row;

        public OverlayWindow() : this(null, null) { }

        public OverlayWindow(MainWindow? main, Game? game)
        {
            AvaloniaXamlLoader.Load(this);
            (_main, _game) = (main, game);
            _refresh.Tick += (_, _) => ShowReadings();
            Opened += (_, _) =>
            {
                NeverActivate();
                _main?.LimitHardware.StartReadingFps();
                _refresh.Start();
            };
            Closed += (_, _) =>
            {
                _refresh.Stop();
                _main?.LimitHardware.StopReadingFps();
            };
            if (Screens.Primary is { } screen)
                Position = new PixelPoint(screen.Bounds.Right - (int)((Width + EdgeMargin) * screen.Scaling), screen.Bounds.Y + (int)(EdgeMargin * screen.Scaling));
            ShowLimits();
            ShowReadings();
        }

        private Border[] Rows() => new[] { "RowPower", "RowFpsLimit" }
            .Select(name => this.FindControl<Border>(name)!).Where(row => row.IsVisible).ToArray();

        private void ShowLimits()
        {
            if (_main == null || _game == null) return;
            this.FindControl<Border>("RowPower")!.IsVisible = _main.LimitHardware.CanLimitPower;
            this.FindControl<Border>("RowFpsLimit")!.IsVisible = _main.LimitHardware.CanLimitFps;
            this.FindControl<TextBlock>("TxtPower")!.Text = _main.DescribePower(_game, _game.PowerLimitWatts);
            this.FindControl<TextBlock>("TxtFpsLimit")!.Text = _main.DescribeFps(_game.FpsLimit);
            var rows = Rows();
            for (var i = 0; i < rows.Length; i++) rows[i].Classes.Set("Active", i == _row);
        }

        private void ShowReadings()
        {
            var fps = _main?.LimitHardware.ReadFps() ?? 0;
            this.FindControl<TextBlock>("TxtFps")!.Text = fps > 0 ? $"{fps:0}" : "–";
            // With the automatic limit this is the one it is using now.
            this.FindControl<TextBlock>("TxtWatts")!.Text = _main?.CurrentWatts is { } watts ? $"{watts} W" : "";
            this.FindControl<TextBlock>("TxtStatus")!.Text = BatteryHelper.Percent() is { } percent ? $"{percent}%   {DateTime.Now:t}" : $"{DateTime.Now:t}";
        }

        internal void HandleGamepad(GamepadButton button)
        {
            switch (button)
            {
                case GamepadButton.DPadUp or GamepadButton.ThumbRightUp: ChangeRow(-1); break;
                case GamepadButton.DPadDown or GamepadButton.ThumbRightDown: ChangeRow(+1); break;
                case GamepadButton.DPadLeft or GamepadButton.ThumbRightLeft: ChangeLimit(-1); break;
                case GamepadButton.DPadRight or GamepadButton.ThumbRightRight: ChangeLimit(+1); break;
            }
        }

        private void ChangeRow(int step)
        {
            _row = Math.Clamp(_row + step, 0, Math.Max(0, Rows().Length - 1));
            ShowLimits();
        }

        private void ChangeLimit(int step)
        {
            if (_main == null || _game == null || Rows().ElementAtOrDefault(_row) is not { } row) return;
            _main.StepLimit(_game, row.Name == "RowPower", step);
            _main.ApplyLimitsSoon(_game);
            ShowLimits();
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern nint GetWindowLongPtr(nint window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern nint SetWindowLongPtr(nint window, int index, nint value);

        /// <summary>A touch on the panel must not take the focus from the game, which could pause or minimize it.</summary>
        private void NeverActivate()
        {
            if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return;
            const int extendedStyle = -20;
            const nint noActivate = 0x08000000, toolWindow = 0x80;
            SetWindowLongPtr(handle.Handle, extendedStyle, GetWindowLongPtr(handle.Handle, extendedStyle) | noActivate | toolWindow);
        }
    }
}
