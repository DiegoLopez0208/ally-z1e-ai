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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OptiscalerClient.Helpers
{
    /// <summary>One configuration measured in one game: the median of its runs.</summary>
    public sealed record MeasuredConfig(string Name, double Fps, double RealFps, double Low, double? Watts, int Runs)
    {
        public string Describe() => Watts is { } watts ? $"{Name}, {watts:0.0} W" : Name;
    }

    /// <summary>Runs that can be compared with each other: same game, resolution, quality and TDP.</summary>
    public sealed record MeasuredGame(string Game, string Conditions, IReadOnlyList<MeasuredConfig> Configs)
    {
        /// <summary>Configurations closer than this are a tie: run-to-run noise is about as large.</summary>
        private const double Tie = 0.03;

        /// <summary>
        /// Most frames actually rendered by the game, since generated ones do not improve response.
        /// Ties (typically an FPS cap) go to the lowest power draw. Null with nothing to compare.
        /// </summary>
        public MeasuredConfig? Best
        {
            get
            {
                if (Configs.Count < 2) return null;
                var top = Configs.Max(c => c.RealFps);
                return Configs.Where(c => c.RealFps >= top * (1 - Tie))
                    .OrderBy(c => c.Watts ?? double.MaxValue).ThenByDescending(c => c.RealFps).First();
            }
        }
    }

    /// <summary>Reads the resumen.csv written by tools/bench/measure.ps1.</summary>
    public static class MeasurementHistory
    {
        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllyZ1E-mediciones");

        public static IReadOnlyList<MeasuredGame> Load(string folder)
        {
            var file = Path.Combine(folder, "resumen.csv");
            return File.Exists(file) ? Parse(File.ReadAllText(file)) : [];
        }

        public static IReadOnlyList<MeasuredGame> Parse(string csv)
        {
            var rows = Rows(csv).ToList();
            if (rows.Count < 2) return [];
            var header = rows[0];

            return rows.Skip(1)
                .Select(cells => header.Zip(cells).GroupBy(p => p.First, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Second, StringComparer.OrdinalIgnoreCase))
                .Where(r => Number(r, "FpsPantalla") > 0)
                .GroupBy(r => (Game: Text(r, "Juego").ToLowerInvariant(), Conditions: Conditions(r).ToLowerInvariant()))
                .Select(g => new MeasuredGame(
                    Path.GetFileNameWithoutExtension(Text(g.First(), "Juego")),
                    Conditions(g.First()),
                    g.GroupBy(ConfigName, StringComparer.OrdinalIgnoreCase).Select(Summarize)
                        .OrderByDescending(c => c.RealFps).ToList()))
                .OrderBy(g => g.Game, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Conditions, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static MeasuredConfig Summarize(IGrouping<string, Dictionary<string, string>> runs)
        {
            double? Median(string column)
            {
                var values = runs.Select(r => Number(r, column)).OfType<double>().Order().ToList();
                if (values.Count == 0) return null;
                var middle = values.Count / 2;
                return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
            }

            var fps = Median("FpsPantalla") ?? 0;
            // Files from 0.2.0 have no FpsReales: derive it from the "-2x" in the name.
            var factor = runs.Key.Split(' ')[0] is [.., '-', var n and >= '2' and <= '9', 'x'] ? n - '0' : 1;
            return new MeasuredConfig(runs.Key, fps, Median("FpsReales") ?? fps / factor, Median("Fps1PctBajo") ?? 0, Median("WattsConsola"), runs.Count());
        }

        private static string ConfigName(Dictionary<string, string> r) =>
            string.Join(" · ", new[] { Text(r, "Config"), Text(r, "Modo") }.Where(t => t.Length > 0));

        private static string Conditions(Dictionary<string, string> r) =>
            string.Join(" · ", new[] { Text(r, "Resolucion"), Text(r, "Calidad"), Text(r, "TdpW") is { Length: > 0 } w ? w + " W" : "" }.Where(t => t.Length > 0));

        private static string Text(Dictionary<string, string> r, string column) => r.GetValueOrDefault(column, "").Trim();

        // Spanish Windows wrote decimal commas before 0.3.0.
        private static double? Number(Dictionary<string, string> r, string column) =>
            double.TryParse(Text(r, column).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

        private static IEnumerable<List<string>> Rows(string csv)
        {
            var row = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            csv = csv.TrimStart('\uFEFF') + "\n";
            for (var i = 0; i < csv.Length; i++)
            {
                var c = csv[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < csv.Length && csv[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = !quoted;
                }
                else if (quoted || (c != ',' && c != '\n' && c != '\r')) cell.Append(c);
                else if (c != '\r')
                {
                    row.Add(cell.ToString());
                    cell.Clear();
                    if (c != '\n') continue;
                    if (row.Count > 1) yield return row;
                    row = [];
                }
            }
        }
    }
}
