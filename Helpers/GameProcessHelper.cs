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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using OptiscalerClient.Models;

namespace OptiscalerClient.Helpers
{
    public static class GameProcessHelper
    {
        [DllImport("kernel32.dll")]
        private static extern nint OpenProcess(uint access, bool inherit, int id);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int size);

        [DllImport("user32.dll")]
        private static extern nint GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out int id);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(nint handle);

        /// <summary>True while any program from the game's folder, or with its executable's name, is running.</summary>
        public static bool IsRunning(Game game)
        {
            var found = false;
            foreach (var process in Process.GetProcesses())
                using (process)
                    found = found || Belongs(game, process.ProcessName, ImagePath(process.Id));
            return found;
        }

        /// <summary>True when the window in front belongs to the game.</summary>
        public static bool IsInFront(Game game) => InFront([game]) != null;

        /// <summary>The game that the window in front belongs to, or null.</summary>
        public static Game? InFront(IEnumerable<Game> games)
        {
            if (!OperatingSystem.IsWindows() || GetForegroundWindow() is var window && window == 0) return null;
            _ = GetWindowThreadProcessId(window, out var id);
            var path = ImagePath(id);
            var name = Path.GetFileNameWithoutExtension(path) ?? "";
            return games.FirstOrDefault(game => Belongs(game, name, path));
        }

        internal static bool Belongs(Game game, string processName, string? path)
        {
            if (!string.IsNullOrEmpty(game.ExecutablePath) &&
                string.Equals(processName, Path.GetFileNameWithoutExtension(game.ExecutablePath), StringComparison.OrdinalIgnoreCase)) return true;
            if (path == null || string.IsNullOrEmpty(game.InstallPath)) return false;
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game.InstallPath)) + Path.DirectorySeparatorChar;
            return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }

        // Asks for the least access possible: it also works with protected games and does not open their memory.
        private static string? ImagePath(int id)
        {
            if (!OperatingSystem.IsWindows()) return null;
            const uint queryLimitedInformation = 0x1000;
            var process = OpenProcess(queryLimitedInformation, false, id);
            if (process == 0) return null;
            var (name, size) = (new StringBuilder(1024), 1024);
            var ok = QueryFullProcessImageNameW(process, 0, name, ref size);
            CloseHandle(process);
            return ok ? name.ToString() : null;
        }
    }
}
