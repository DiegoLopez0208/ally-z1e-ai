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
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;

namespace OptiscalerClient.Services;

/// <summary>Files with the wide background and the transparent logo of a game; null when there is none.</summary>
public sealed record GameArt(string? Hero, string? Logo);

// Background and logo of each game: Steam's own cache on this computer first, then its public image servers.
public partial class GameMetadataService
{
    private static readonly TimeSpan ArtRetry = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, (DateTime Asked, Task<GameArt> Art)> ArtRequests = new();

    /// <summary>Asks once per game; a game without a background is asked again after a while, since the
    /// console may just have been offline.</summary>
    public Task<GameArt> GetArtAsync(Game game)
    {
        var key = SanitizeFileName(!string.IsNullOrEmpty(game.AppId) ? game.AppId : game.Name);
        if (ArtRequests.TryGetValue(key, out var known)
            && (!known.Art.IsCompleted || (known.Art.IsCompletedSuccessfully && known.Art.Result.Hero != null) || DateTime.UtcNow - known.Asked < ArtRetry))
            return known.Art;
        var task = Task.Run(() => FindArtAsync(game, key));
        ArtRequests[key] = (DateTime.UtcNow, task);
        return task;
    }

    private async Task<GameArt> FindArtAsync(Game game, string key)
    {
        try
        {
            var folder = Path.Combine(AppPaths.GetAppDataRoot(), "Art");
            string heroPath = Path.Combine(folder, key + ".hero.jpg"), logoPath = Path.Combine(folder, key + ".logo.png");
            string? hero = File.Exists(heroPath) ? heroPath : null, logo = File.Exists(logoPath) ? logoPath : null;
            if (hero != null) return new GameArt(hero, logo);

            var appId = game.Platform == GamePlatform.Steam && int.TryParse(game.AppId, out var own) ? own : await FindSteamAppIdAsync(game.Name);
            if (appId is not { } id) return new GameArt(null, null);

            hero = LauncherCoverLocator.FindSteamArt($"{id}", "library_hero.jpg");
            logo = LauncherCoverLocator.FindSteamArt($"{id}", "logo.png");
            if (hero != null && logo != null) return new GameArt(hero, logo);

            Directory.CreateDirectory(folder);
            var urls = new Lazy<Task<JsonElement?>>(() => GetSteamAssetsAsync(id));
            hero ??= await DownloadArtAsync(id, "library_hero.jpg", "library_hero", heroPath, urls);
            logo ??= await DownloadArtAsync(id, "logo.png", "logo", logoPath, urls);
            return new GameArt(hero, logo);
        }
        catch (Exception ex)
        {
            _diagnostics.Log(() => $"[Art] {game.Name}: {ex.GetType().Name}: {ex.Message}");
            return new GameArt(null, null);
        }
    }

    /// <summary>Only an exact title counts: the background of another game is worse than none.</summary>
    private async Task<int?> FindSteamAppIdAsync(string name)
    {
        var clean = CleanGameName(name);
        using var response = await _httpClient.GetAsync($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(clean)}&l=english&cc=US");
        if (!response.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("items", out var items) || FindBestMatch(items, clean) is not { } match) return null;
        return NormalizeTitle(match.GetProperty("name").GetString() ?? "") == NormalizeTitle(clean) ? match.GetProperty("id").GetInt32() : null;
    }

    /// <summary>The fixed address works for most games; recent ones only have the address the store gives.</summary>
    private async Task<string?> DownloadArtAsync(int appId, string file, string asset, string path, Lazy<Task<JsonElement?>> assets)
    {
        var (_, bytes) = await TryFetchImageBytesAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/{file}", null, CancellationToken.None);
        if (bytes == null && await assets.Value is { } known
            && known.TryGetProperty("asset_url_format", out var format) && known.TryGetProperty(asset, out var name))
            (_, bytes) = await TryFetchImageBytesAsync("https://shared.akamai.steamstatic.com/store_item_assets/" + format.GetString()!.Replace("${FILENAME}", name.GetString()), null, CancellationToken.None);
        if (bytes == null) return null;
        // Moved into place when complete, so closing the app halfway never leaves half an image.
        await File.WriteAllBytesAsync(path + ".part", bytes);
        File.Move(path + ".part", path, overwrite: true);
        return path;
    }
}
