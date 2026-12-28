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
using System.Text.Json.Serialization;

namespace OptiscalerClient.Models
{
    /// <summary>An upscaler and how much it enlarges the image.</summary>
    public sealed record GraphicsChoice(OutputUpscalerBackend Upscaler, UpscalingQualityPreset Quality)
    {
        public override string ToString() => $"{Upscaler switch
        {
            OutputUpscalerBackend.Fsr4 => "FSR 4",
            OutputUpscalerBackend.Fsr3 => "FSR 3",
            _ => Upscaler.ToString()
        }} {Quality}";
    }

    /// <summary>The last session of a choice with one FPS target and power limit.</summary>
    public sealed class GraphicsResult
    {
        public GraphicsChoice Choice { get; set; } = new(OutputUpscalerBackend.Default, UpscalingQualityPreset.GameControlled);
        public int TargetFps { get; set; }
        public int? PowerLimitWatts { get; set; }
        public double Fps { get; set; }
        /// <summary>Times in a row that it did not reach the target; 0 if the last one did.</summary>
        public int Failures { get; set; }
        /// <summary>Sessions since then in which a lighter choice did reach it.</summary>
        public int GoodSince { get; set; }
    }

    /// <summary>
    /// Chooses the upscaler and quality of a game from how its own sessions went: the best image that holds the
    /// target. OptiScaler reads them when the game opens, so there is one choice per session.
    /// </summary>
    public sealed class GraphicsTuning
    {
        // A capped game always averages a little less than its cap.
        private const double Reached = 0.95;
        private const double Tie = 1.03;
        private const int GoodSessionsToRetry = 3;

        public bool Enabled { get; set; }
        /// <summary>Whether this installation can use FSR 4.</summary>
        public bool HasFsr4 { get; set; }
        /// <summary>What OptiScaler.ini has now; null while the user's own values are there.</summary>
        public GraphicsChoice? Current { get; set; }
        /// <summary>What this session can be judged by: Current, if it was written without problems before playing.</summary>
        [JsonIgnore] public GraphicsChoice? Active { get; set; }
        public List<GraphicsResult> Results { get; set; } = [];
        public GraphicsResult? Last { get; set; }

        // To leave everything as it was when it is turned off.
        public Dictionary<string, string>? OriginalIni { get; set; }
        public GameUpscalingQualitySettings? OriginalQuality { get; set; }
        public GameOutputUpscalerSettings? OriginalUpscaler { get; set; }

        /// <summary>
        /// From the best image to the lightest. This order is a judgement, not a measurement: FSR 4 looks better
        /// enlarging more than FSR 3 enlarging less, but costs more on the Z1 Extreme, which runs its INT8 version.
        /// </summary>
        public static IReadOnlyList<GraphicsChoice> Choices(bool hasFsr4)
        {
            var best = hasFsr4 ? OutputUpscalerBackend.Fsr4 : OutputUpscalerBackend.XeSS;
            return
            [
                new(best, UpscalingQualityPreset.Quality), new(best, UpscalingQualityPreset.Balanced), new(best, UpscalingQualityPreset.Performance),
                new(OutputUpscalerBackend.Fsr3, UpscalingQualityPreset.Balanced), new(OutputUpscalerBackend.Fsr3, UpscalingQualityPreset.Performance)
            ];
        }

        /// <summary>What the next session should use.</summary>
        public GraphicsChoice Next(int targetFps, int? powerLimitWatts)
        {
            var choices = Choices(HasFsr4);
            var results = choices.Select(c => Find(c, targetFps, powerLimitWatts)).ToList();

            var good = results.FindIndex(r => r is { Failures: 0 });
            if (good > 0 && results[good - 1] is { Failures: > 0 } above && above.GoodSince >= GoodSessionsToRetry * above.Failures) return choices[good - 1];
            if (good >= 0) return choices[good];

            var untried = results.FindIndex(r => r == null);
            if (untried == 0) return choices[0];
            // Fewer pixels gave no more frames: the processor is the limit, so going on would only blur the image.
            var useless = untried >= 2 && results[untried - 1]!.Choice.Upscaler == results[untried - 2]!.Choice.Upscaler
                          && results[untried - 1]!.Fps < results[untried - 2]!.Fps * Tie;
            if (untried > 0 && !useless) return choices[untried];

            var tried = results.OfType<GraphicsResult>().ToList();
            var fastest = tried.Max(r => r.Fps);
            return tried.First(r => r.Fps * Tie >= fastest).Choice;
        }

        public void Record(GraphicsChoice choice, int targetFps, int? powerLimitWatts, double fps)
        {
            var result = Find(choice, targetFps, powerLimitWatts);
            if (result == null)
                Results.Add(result = new GraphicsResult { Choice = choice, TargetFps = targetFps, PowerLimitWatts = powerLimitWatts });
            result.Fps = fps;
            result.GoodSince = 0;
            result.Failures = fps >= targetFps * Reached ? 0 : result.Failures + 1;
            Last = result;
            if (result.Failures > 0) return;
            foreach (var other in Results.Where(r => r.Failures > 0 && r.TargetFps == targetFps && r.PowerLimitWatts == powerLimitWatts)) other.GoodSince++;
        }

        private GraphicsResult? Find(GraphicsChoice choice, int targetFps, int? powerLimitWatts) =>
            Results.Find(r => r.Choice == choice && r.TargetFps == targetFps && r.PowerLimitWatts == powerLimitWatts);
    }
}
