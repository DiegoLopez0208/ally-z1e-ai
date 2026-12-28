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
        /// <summary>Whether the driver can tell the frame rate, which the automatic power limit needs.</summary>
        bool CanReadFps { get; }
        void StartReadingFps();
        /// <summary>Frames per second on screen, or 0 if unknown.</summary>
        double ReadFps();
        void StopReadingFps();
    }

    /// <summary>What to put back when the game closes. Null parts were not changed.</summary>
    public sealed record LimitSnapshot(int? PowerMode, int? FpsLimit);

    /// <summary>How a session with the automatic upscaler went.</summary>
    public sealed record SessionResult(GraphicsChoice Choice, int TargetFps, int? PowerLimitWatts, double Fps);

    /// <summary>
    /// Applies a game's power and FPS limits while it runs. Both are settings of the whole console, so the
    /// previous ones are saved to disk first and put back when the game closes, or on the next start after a crash.
    /// </summary>
    public sealed class GameLimiter(ILimitHardware hardware, Action<LimitSnapshot?> save, Func<Game, bool> isRunning, LimitSnapshot? pending = null)
    {
        // 30 W is what ASUS itself allows on the charger.
        public const int MinWatts = 7, MaxWatts = 30;

        /// <summary>Stored as the power limit of a game: the lowest one that holds its frame rate, see <see cref="PowerTuner"/>.</summary>
        public const int Auto = 0;

        // On battery the console does not go over 25 W.
        private const int MaxWattsOnBattery = 25, FirstAutoWatts = 15, DefaultAutoFps = 60;
        // Shorter sessions are mostly menus and loading.
        private const int ReadingsWorthSaving = 120;

        public static readonly IReadOnlyList<int?> PowerOptions = [null, Auto, 7, 10, 13, 15, 18, 20, 25, 30];
        public static readonly IReadOnlyList<int?> FpsOptions = [null, 30, 40, 45, 50, 60, 75, 90, 120];

        /// <summary>ASUS's "Performance" mode, used when the previous one could not be read.</summary>
        private const int BalancedMode = 0;
        private static readonly TimeSpan Poll = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

        /// <summary>The frame rate that the automatic limit holds: the game's own limit, or 60.</summary>
        public static int AutoTarget(Game game) => game.FpsLimit ?? DefaultAutoFps;

        private readonly Lock _lock = new();
        private LimitSnapshot? _previous = pending;
        private CancellationTokenSource? _watch;

        internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
        internal Func<DateTime> Now { get; init; } = () => DateTime.UtcNow;
        internal Func<bool?> OnCharger { get; init; } = () => null;
        internal Action<string> Log { get; init; } = _ => { };
        /// <summary>Whether the game is the window in front: only then is the frame rate on screen its own.</summary>
        internal Func<Game, bool> IsInFront { get; init; } = _ => true;
        /// <summary>Called when a session with the automatic limit ends.</summary>
        internal Action<Game, AutoPowerResult> Tuned { get; init; } = (_, _) => { };
        /// <summary>Called when a session with the automatic upscaler ends.</summary>
        internal Action<Game, SessionResult> Measured { get; init; } = (_, _) => { };
        internal Task Watching { get; private set; } = Task.CompletedTask;

        /// <summary>The power limit in force, or null if the console keeps its own.</summary>
        public int? CurrentWatts { get; private set; }

        /// <summary>
        /// Call right before starting the game, or while it runs after changing its limits. False if a limit was
        /// refused; the game can start anyway.
        /// </summary>
        public bool Start(Game game)
        {
            lock (_lock)
            {
                _watch?.Cancel();

                var watts = hardware.CanLimitPower ? game.PowerLimitWatts : null;
                var auto = watts == Auto && hardware.CanReadFps;
                var choice = hardware.CanReadFps && game.GraphicsTuning is { Enabled: true } tuning ? tuning.Active : null;
                var measuring = choice == null ? null : new SessionResult(choice, AutoTarget(game), game.PowerLimitWatts, 0);
                if (watts == Auto) watts = auto ? FirstWatts(game) : null;
                // Without a cap the game would spend the power on frames over the target.
                var fps = hardware.CanLimitFps ? game.FpsLimit ?? (auto || measuring != null ? AutoTarget(game) : null) : null;
                // Only what this game leaves alone: resetting the rest would show while playing.
                Release(watts == null, fps == null);
                if (watts == null && fps == null && measuring == null) return true;

                if (watts != null || fps != null) _previous = new LimitSnapshot(
                    _previous?.PowerMode ?? (watts == null ? null : hardware.ReadPowerMode() ?? BalancedMode),
                    _previous?.FpsLimit ?? (fps == null ? null : hardware.ReadFpsLimit()));
                save(_previous);

                var accepted = (watts == null || SetPower(watts.Value)) & (fps == null || hardware.SetFpsLimit(fps.Value));
                Log($"{game.Name}: {watts?.ToString() ?? "-"} W, {fps?.ToString() ?? "-"} FPS, accepted: {accepted}");
                _watch = new CancellationTokenSource();
                Watching = WatchAsync(Watching, game, AutoTarget(game), watts, auto ? new PowerTuner(AutoTarget(game), watts!.Value, MinWatts, MaxWatts) : null, measuring, _watch.Token);
                return accepted;
            }
        }

        /// <summary>Puts the previous limits back. Whatever the driver refuses stays saved for another try.</summary>
        public void Restore()
        {
            lock (_lock) Release(true, true);
        }

        private void Release(bool releasePower, bool releaseFps)
        {
            if (releasePower) CurrentWatts = null;
            if (_previous is not { } previous) return;
            var power = releasePower && previous.PowerMode is { } mode && hardware.ResetPower(mode) ? null : previous.PowerMode;
            var fps = releaseFps && previous.FpsLimit is { } cap && hardware.SetFpsLimit(cap) ? null : previous.FpsLimit;
            if (releasePower && power != null || releaseFps && fps != null) Log("The driver refused to restore the previous limits");
            var left = power == null && fps == null ? null : new LimitSnapshot(power, fps);
            if (left == previous) return;
            _previous = left;
            save(_previous);
        }

        public void Stop()
        {
            lock (_lock)
            {
                _watch?.Cancel();
                Restore();
            }
        }

        private bool SetPower(int watts)
        {
            if (watts is < MinWatts or > MaxWatts || !hardware.SetPower(watts)) return false;
            CurrentWatts = watts;
            return true;
        }

        /// <summary>Where the last session with the same target ended up, to skip the search.</summary>
        private static int FirstWatts(Game game) =>
            game.AutoPower is { } last && last.TargetFps == AutoTarget(game) ? Math.Clamp((int)Math.Round(last.Watts), MinWatts, MaxWatts) : FirstAutoWatts;

        /// <summary>One poll. If something needs the frame rate, it takes a reading each second; the tuner may change the power.</summary>
        private async Task WaitAsync(Game game, PowerTuner? tuner, List<double>? readings, CancellationToken token)
        {
            if (tuner == null && readings == null)
            {
                await Delay(Poll, token).ConfigureAwait(false);
                return;
            }
            for (var i = 0; i < Poll.TotalSeconds; i++)
            {
                await Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                if (!IsInFront(game)) continue;
                var fps = hardware.ReadFps();
                if (fps > 0) readings?.Add(fps);
                if (tuner == null) continue;
                tuner.Max = OnCharger() == false ? MaxWattsOnBattery : MaxWatts;
                var before = tuner.Watts;
                if (tuner.Read(fps, Now()) == before) continue;
                lock (_lock)
                {
                    token.ThrowIfCancellationRequested();
                    SetPower(tuner.Watts);
                }
            }
        }

        private async Task WatchAsync(Task before, Game game, int target, int? watts, PowerTuner? tuner, SessionResult? measuring, CancellationToken token)
        {
            await Task.Yield();
            await before.ConfigureAwait(false); // Already cancelled; one at a time.
            var readings = measuring == null ? null : new List<double>();
            var reading = tuner != null || readings != null;
            if (reading) hardware.StartReadingFps();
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
                            SetPower(tuner?.Watts ?? limit);
                        }
                    await WaitAsync(game, tuner, readings, token).ConfigureAwait(false);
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
            finally
            {
                if (reading) hardware.StopReadingFps();
                if (readings?.Count >= ReadingsWorthSaving)
                {
                    Log($"{game.Name}: {readings.Average():0.0} FPS with {measuring!.Choice}, {readings.Count} readings");
                    Measured(game, measuring with { Fps = Math.Round(readings.Average(), 1) });
                }
                if (tuner != null)
                {
                    Log($"{game.Name}: {tuner.AverageFps:0.0} FPS with {tuner.AverageWatts:0.0} W, {tuner.Readings} readings");
                    if (tuner.Readings >= ReadingsWorthSaving)
                        Tuned(game, new AutoPowerResult(target, Math.Round(tuner.AverageFps, 1), Math.Round(tuner.AverageWatts, 1)));
                }
            }

            lock (_lock)
                if (!token.IsCancellationRequested) Restore();
        }
    }
}
