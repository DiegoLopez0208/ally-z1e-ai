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

namespace OptiscalerClient.Helpers
{
    /// <summary>
    /// Looks for the lowest power limit that holds a frame rate, one FPS reading per second. There is no way to
    /// know the headroom of a capped game, so it lowers the limit until frames drop, goes back up, and leaves the
    /// limit that failed alone for a while.
    /// </summary>
    public sealed class PowerTuner
    {
        private const int LowReadingsToRaise = 2, GoodReadingsToLower = 10;
        // A climb this long without more frames means that power is not what holds the game back.
        private const int UselessClimbWatts = 6;
        private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(1), LongestWait = TimeSpan.FromMinutes(2);
        // Short, because the game may be slow only for lack of power; looking again costs a few seconds.
        private static readonly TimeSpan StuckWait = TimeSpan.FromSeconds(40);

        private readonly int _target, _min;
        private double _goal;
        private int _low, _good;
        private double _lowSum;
        private int _recent;
        private double _recentSum;

        // The limit that was not enough, and until when not to try it again.
        private int _failed;
        private DateTime _failedUntil;
        private TimeSpan _failedWait = FirstWait;

        // Where the current climb began.
        private (int Watts, double Fps)? _climb;
        private DateTime _goalUntil;

        private int _readings;
        private double _fpsSum, _wattsSum;

        public PowerTuner(int targetFps, int startWatts, int minWatts, int maxWatts)
        {
            (_target, _goal, _min, Max) = (targetFps, targetFps, minWatts, maxWatts);
            Watts = Math.Clamp(startWatts, minWatts, maxWatts);
        }

        public int Watts { get; private set; }

        /// <summary>Highest limit it may use; lower on battery.</summary>
        public int Max { get; set; }

        public int Readings => _readings;
        public double AverageFps => _readings == 0 ? 0 : _fpsSum / _readings;
        public double AverageWatts => _readings == 0 ? 0 : _wattsSum / _readings;

        /// <summary>Takes one reading and returns the limit to use from now on.</summary>
        public int Read(double fps, DateTime now)
        {
            if (Watts > Max) Watts = Max;
            // Zero is a loading screen or a missing reading, not a slow game.
            if (!(fps > 0)) return Watts;
            _readings++;
            _fpsSum += fps;
            _wattsSum += Watts;

            // The game was stuck below the target: try the real target again when it speeds up or after a while.
            if (_goal < _target && (fps > _goal * 1.1 || now >= _goalUntil)) SetGoal(_target);

            if (fps < _goal * 0.95)
            {
                _good = 0;
                _low++;
                _lowSum += fps;
                if (_low >= LowReadingsToRaise) Raise(_lowSum / _low, now);
            }
            else
            {
                (_low, _lowSum) = (0, 0);
                _climb = null;
                _good = fps >= _goal * 0.98 ? _good + 1 : 0;
                (_recent, _recentSum) = (_recent + 1, _recentSum + fps);
                if (_good >= GoodReadingsToLower) Lower(now);
                else if (_recent >= GoodReadingsToLower)
                {
                    // Never slow enough to react at once, but always a little short.
                    if (_recentSum / _recent < _goal * 0.975) Raise(_recentSum / _recent, now);
                    (_recent, _recentSum) = (0, 0);
                }
            }
            return Watts;
        }

        private void Raise(double fps, DateTime now)
        {
            (_low, _lowSum, _recent, _recentSum) = (0, 0, 0, 0);
            _climb ??= (Watts, fps);
            var (from, before) = _climb.Value;

            var climbed = Watts - from;
            if (climbed >= UselessClimbWatts || (climbed >= 2 && Watts >= Max))
            {
                if (fps < before * (1 + 0.05 * climbed / UselessClimbWatts))
                {
                    // Limited by the processor, a cutscene or the game's own cap: hold what it gives instead.
                    Watts = from;
                    SetGoal(before);
                    _goalUntil = now + StuckWait;
                    return;
                }
                // It helped so far. Judge the rest of the climb on its own.
                _climb = (Watts, fps);
                from = Watts;
            }
            if (Watts >= Max) return;

            if (from == Watts)
            {
                _failedWait = Watts == _failed ? Longer(_failedWait) : FirstWait;
                (_failed, _failedUntil) = (Watts, now + _failedWait);
            }
            Watts = Math.Min(Max, Watts + (fps < _goal * 0.85 ? 3 : fps < _goal * 0.9 ? 2 : 1));
        }

        private void Lower(DateTime now)
        {
            (_good, _recent, _recentSum) = (0, 0, 0);
            // The limit that failed is enough now: the scene got lighter.
            if (Watts <= _failed) _failed = 0;
            // Big steps while far from the limit that failed.
            var next = Math.Max(_min, Watts - (_failed == 0 || Watts > _failed + 4 ? 2 : 1));
            if (next <= _failed && now < _failedUntil) next = Math.Min(Watts, _failed + 1);
            Watts = next;
        }

        private void SetGoal(double goal)
        {
            _goal = goal;
            _climb = null;
            _failed = 0;
            (_low, _lowSum, _good, _recent, _recentSum) = (0, 0, 0, 0, 0);
        }

        private static TimeSpan Longer(TimeSpan wait) => wait * 2 < LongestWait ? wait * 2 : LongestWait;
    }
}
