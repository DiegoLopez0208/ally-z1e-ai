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
using System.Threading;
using System.Threading.Tasks;
using OptiscalerClient.Models;

namespace OptiscalerClient.Helpers
{
    /// <summary>The console's power and frame rate controls. Setters return whether the driver accepted the value.</summary>
    public interface ILimitHardware
    {
        bool CanLimitPower { get; }
        bool CanLimitFps { get; }
        /// <summary>The active ASUS performance mode, or null if it cannot be read.</summary>
        int? ReadPowerMode();
        bool SetPower(int watts);
        /// <summary>Goes back to a performance mode, which brings its own power limits.</summary>
        bool ResetPower(int mode);
        /// <summary>The driver's frame rate cap; 0 means off.</summary>
        int ReadFpsLimit();
        bool SetFpsLimit(int fps);
    }

    /// <summary>What to put back when the game closes. Null parts were not changed.</summary>
    public sealed record LimitSnapshot(int? PowerMode, int? FpsLimit);

    /// <summary>
    /// Applies a game's power and FPS limits while it runs. Both are settings of the whole console, so the
    /// previous ones are saved to disk first and put back when the game closes, or on the next start after a crash.
    /// </summary>
    public sealed class GameLimiter(ILimitHardware hardware, Action<LimitSnapshot?> save, Func<Game, bool> isRunning, LimitSnapshot? pending = null)
    {
        // 30 W is what ASUS itself allows on the charger.
        public const int MinWatts = 7, MaxWatts = 30;
        public static readonly IReadOnlyList<int?> PowerOptions = [null, 7, 10, 13, 15, 18, 20, 25, 30];
        public static readonly IReadOnlyList<int?> FpsOptions = [null, 30, 40, 45, 50, 60, 75, 90, 120];

        /// <summary>ASUS's "Performance" mode, used when the previous one could not be read.</summary>
        private const int BalancedMode = 0;
        private static readonly TimeSpan Poll = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

        private readonly Lock _lock = new();
        private LimitSnapshot? _previous = pending;
        private CancellationTokenSource? _watch;

        internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
        internal Func<DateTime> Now { get; init; } = () => DateTime.UtcNow;
        internal Func<bool?> OnCharger { get; init; } = () => null;
        internal Action<string> Log { get; init; } = _ => { };
        internal Task Watching { get; private set; } = Task.CompletedTask;

        /// <summary>Call right before starting the game. False if a limit was refused; the game can start anyway.</summary>
        public bool Start(Game game)
        {
            lock (_lock)
            {
                _watch?.Cancel();
                Restore();

                var watts = hardware.CanLimitPower ? game.PowerLimitWatts : null;
                var fps = hardware.CanLimitFps ? game.FpsLimit : null;
                if (watts == null && fps == null) return true;

                _previous = new LimitSnapshot(
                    _previous?.PowerMode ?? (watts == null ? null : hardware.ReadPowerMode() ?? BalancedMode),
                    _previous?.FpsLimit ?? (fps == null ? null : hardware.ReadFpsLimit()));
                save(_previous);

                var accepted = (watts == null || SetPower(watts.Value)) & (fps == null || hardware.SetFpsLimit(fps.Value));
                Log($"{game.Name}: {watts?.ToString() ?? "-"} W, {fps?.ToString() ?? "-"} FPS, accepted: {accepted}");
                _watch = new CancellationTokenSource();
                Watching = WatchAsync(game, watts, _watch.Token);
                return accepted;
            }
        }

        /// <summary>Puts the previous limits back. Whatever the driver refuses stays saved for another try.</summary>
        public void Restore()
        {
            lock (_lock)
            {
                if (_previous is not { } previous) return;
                var power = previous.PowerMode is { } mode && !hardware.ResetPower(mode) ? previous.PowerMode : null;
                var fps = previous.FpsLimit is { } cap && !hardware.SetFpsLimit(cap) ? previous.FpsLimit : null;
                _previous = power == null && fps == null ? null : new LimitSnapshot(power, fps);
                Log(_previous == null ? "Previous limits restored" : "The driver refused to restore the previous limits");
                save(_previous);
            }
        }

        public void Stop()
        {
            lock (_lock)
            {
                _watch?.Cancel();
                Restore();
            }
        }

        private bool SetPower(int watts) => watts is >= MinWatts and <= MaxWatts && hardware.SetPower(watts);

        private async Task WatchAsync(Game game, int? watts, CancellationToken token)
        {
            await Task.Yield();
            try
            {
                var deadline = Now() + StartTimeout;
                while (!isRunning(game) && Now() < deadline) await Delay(Poll, token).ConfigureAwait(false);

                // Armoury Crate sets its own limits when a game opens, the console wakes up or the charger
                // changes. Set ours again then, and once more shortly after in case it was slower. Not all
                // the time, so that a change the player makes by hand while playing is respected.
                var (polls, gone, last, charger) = (0, isRunning(game) ? 0 : 3, Now(), OnCharger());
                while (gone < 3)
                {
                    if (watts is { } limit && polls is 0 or 5)
                        lock (_lock)
                        {
                            token.ThrowIfCancellationRequested();
                            SetPower(limit);
                        }
                    await Delay(Poll, token).ConfigureAwait(false);
                    polls++;
                    var (time, plugged) = (Now(), OnCharger());
                    if (time - last > Poll * 6 || plugged != charger) polls = 0;
                    (last, charger) = (time, plugged);
                    // Several polls in a row: launchers close before the game they start opens.
                    gone = isRunning(game) ? 0 : gone + 1;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log($"Stopped watching {game.Name}: {ex.Message}"); }

            lock (_lock)
                if (!token.IsCancellationRequested) Restore();
        }
    }
}
