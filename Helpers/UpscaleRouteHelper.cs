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

using OptiscalerClient.Models;

namespace OptiscalerClient.Helpers
{
    public enum UpscaleRoute
    {
        /// <summary>The game ships DLSS/FSR/XeSS: OptiScaler can replace it (FSR 4).</summary>
        Native,
        /// <summary>Unreal Engine DX11 game covered by Luma, which adds the missing upscaler.</summary>
        Luma,
        /// <summary>On the wiki list but no upscaler found on disk: usually needs a game-specific mod.</summary>
        Mod,
        /// <summary>Nothing to hook into: scale the final image from outside the game.</summary>
        Universal,
        /// <summary>Anti-cheat present: never recommend touching the game's files.</summary>
        AntiCheat
    }

    /// <summary>Picks the best way to upscale a game out of what the scan and the wiki list know.</summary>
    public static class UpscaleRouteHelper
    {
        public static UpscaleRoute Recommend(Game game, CompatibilityListEntry? entry, bool hasAntiCheat)
        {
            if (hasAntiCheat) return UpscaleRoute.AntiCheat;
            if (entry?.Status == CompatibilityStatus.NotCompatible) return UpscaleRoute.Universal;
            // Files OptiScaler or a swap put there say nothing about what the game supports.
            if (game.DlssIsNative || game.FsrIsNative || game.XessIsNative) return UpscaleRoute.Native;
            if (entry == null) return UpscaleRoute.Universal;
            if (entry.IsLumaUnrealEngine) return UpscaleRoute.Luma;
            return entry.Status == CompatibilityStatus.Unconfirmed ? UpscaleRoute.Universal : UpscaleRoute.Mod;
        }
    }
}
