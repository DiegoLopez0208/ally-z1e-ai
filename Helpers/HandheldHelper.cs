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
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OptiscalerClient.Helpers
{
    public static class BatteryHelper
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte Ac, Flags, Percent, Saver;
            public int Life, FullLife;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemPowerStatus(out PowerStatus status);

        /// <summary>Charge left, or null without a battery (255 means Windows does not know).</summary>
        public static int? Percent() =>
            OperatingSystem.IsWindows() && GetSystemPowerStatus(out var s) && s.Percent <= 100 ? s.Percent : null;
    }

    public static class HandheldHelper
    {
        // Product names as reported by the BIOS of each console.
        private static readonly string[] Consoles = ["ROG Ally", "ROG Xbox Ally", "Legion Go", "Claw A", "Claw 8", "Jupiter", "Galileo", "AYANEO", "GPD WIN"];

        public static bool IsHandheld(string? productName) =>
            productName != null && Array.Exists(Consoles, c => productName.Contains(c, StringComparison.OrdinalIgnoreCase));

        public static bool IsThisDevice()
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            // Lenovo puts the model code in the product name and "Legion Go" in the version.
            return IsHandheld(bios?.GetValue("SystemProductName") as string) || IsHandheld(bios?.GetValue("SystemVersion") as string);
        }
    }
}
