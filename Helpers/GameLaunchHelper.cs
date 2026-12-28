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
using System.IO;
using System.Linq;
using System.Text.Json;
using OptiscalerClient.Models;

namespace OptiscalerClient.Helpers
{
    /// <summary>Decides what to start to play a game: its store when the store has a link for it, otherwise the executable.</summary>
    public static class GameLaunchHelper
    {
        public static string EpicManifests => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");

        /// <summary>A URI or an existing file, or null when there is nothing to start.</summary>
        public static string? Resolve(Game game, string epicManifests)
        {
            // Going through the store keeps cloud saves, playtime and DRM working.
            if (game.Platform == GamePlatform.Steam && uint.TryParse(game.AppId, out var steamId))
                return $"steam://rungameid/{steamId}";

            if (game.Platform == GamePlatform.Epic && EpicAppName(game.AppId, epicManifests) is { } appName)
                return $"com.epicgames.launcher://apps/{Uri.EscapeDataString(appName)}?action=launch&silent=true";

            // Game Pass executables refuse to start directly; Microsoft ships this helper next to them.
            if (game.Platform == GamePlatform.Xbox)
            {
                var helper = Path.Combine(game.InstallPath, "Content", "gamelaunchhelper.exe");
                if (File.Exists(helper)) return helper;
            }

            return File.Exists(game.ExecutablePath) ? game.ExecutablePath : null;
        }

        // The scanner stores the catalog id, but the launcher only understands the app name.
        private static string? EpicAppName(string catalogItemId, string manifests)
        {
            if (string.IsNullOrEmpty(catalogItemId) || !Directory.Exists(manifests)) return null;
            foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
            {
                try
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(file));
                    if (json.RootElement.TryGetProperty("CatalogItemId", out var id) && id.GetString() == catalogItemId
                        && json.RootElement.TryGetProperty("AppName", out var name) && name.GetString() is { Length: > 0 } value)
                        return value;
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    // A half-written manifest belongs to a game still installing: skip it.
                }
            }
            return null;
        }
    }
}
