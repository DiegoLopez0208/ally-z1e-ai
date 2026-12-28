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
using System.Threading;
using Microsoft.Win32.SafeHandles;
using OptiscalerClient.Helpers;

namespace OptiscalerClient.Services
{
    /// <summary>
    /// Power through the ASUS ACPI driver and frame rate through the AMD driver (ADL). Neither needs administrator
    /// rights nor touches the game. Device ids and structures follow G-Helper (https://github.com/seerge/g-helper, GPL-3.0).
    /// </summary>
    public sealed class AllyLimitHardware : ILimitHardware
    {
        private const uint SetDevice = 0x53564544, GetDevice = 0x53545344;
        private const uint PerformanceMode = 0x00120075, SustainedLimit = 0x001200A3, SlowLimit = 0x001200A0, FastLimit = 0x001200C1;

        private readonly SafeFileHandle? _acpi;
        private readonly nint _adl;
        private readonly int _adapter = -1;

        public AllyLimitHardware()
        {
            if (!OperatingSystem.IsWindows()) return;
            // The same driver exists in ASUS laptops, where these watts would mean something else.
            if (HandheldHelper.IsThisDevice("ROG Ally", "ROG Xbox Ally"))
            {
                _acpi = CreateFileW(@"\\.\ATKACPI", 0xC0000000, 3, 0, 3, 0x80, 0);
                CanLimitPower = !_acpi.IsInvalid && Get(SlowLimit) >= 0;
            }
            try
            {
                if (ADL2_Main_Control_Create(Allocate, 1, out _adl) == 0) _adapter = FindIntegratedGpu();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
            CanReadFps = ReadsFrameRate();
            CanLimitFps = HandheldHelper.IsThisDevice() && ReadsFps;
        }

        public bool CanLimitPower { get; }
        public bool CanLimitFps { get; }

        /// <summary>The AMD driver answers, on any PC. Offered only on consoles: elsewhere games may use another GPU.</summary>
        internal bool ReadsFps => _adapter >= 0 && ADL2_FPS_Settings_Get(_adl, _adapter, out _) == 0;

        public int? ReadPowerMode() => Get(PerformanceMode) is >= 0 and <= 4 and var mode ? mode : null;

        public bool SetPower(int watts)
        {
            if (!CanLimitPower) return false;
            var accepted = Set(SustainedLimit, watts) & Set(SlowLimit, watts);
            Set(FastLimit, watts); // Not every firmware has it.
            return accepted;
        }

        public bool ResetPower(int mode)
        {
            if (!CanLimitPower) return false;
            // Some firmwares ignore a change to the mode they are already in, which would keep our watts.
            Set(PerformanceMode, mode == 0 ? 2 : 0);
            Thread.Sleep(1000);
            return Set(PerformanceMode, mode);
        }

        public int ReadFpsLimit() =>
            _adapter >= 0 && ADL2_FPS_Settings_Get(_adl, _adapter, out var s) == 0 && s.AcEnabled != 0 ? s.AcCurrent : 0;

        public bool SetFpsLimit(int fps)
        {
            if (_adapter < 0) return false;
            if (fps <= 0) return ADL2_FPS_Settings_Reset(_adl, _adapter) == 0;
            return ADL2_FPS_Settings_Set(_adl, _adapter, new FpsInput { Global = 1, AcCurrent = fps, DcCurrent = fps }) == 0;
        }

        public bool CanReadFps { get; }

        // The driver counts the frames of the main screen, whichever program draws them.
        // The automatic limit and the overlay can read at the same time.
        private int _readers;

        public void StartReadingFps()
        {
            if (_adapter >= 0 && Interlocked.Increment(ref _readers) == 1) ADL2_Adapter_FrameMetrics_Start(_adl, _adapter, 0);
        }

        public double ReadFps() => _adapter >= 0 && ADL2_Adapter_FrameMetrics_Get(_adl, _adapter, 0, out var fps) == 0 ? fps : 0;

        public void StopReadingFps()
        {
            if (_adapter >= 0 && Interlocked.Decrement(ref _readers) == 0) ADL2_Adapter_FrameMetrics_Stop(_adl, _adapter, 0);
        }

        private bool ReadsFrameRate()
        {
            if (_adapter < 0) return false;
            try
            {
                if (ADL2_Adapter_FrameMetrics_Start(_adl, _adapter, 0) != 0) return false;
                var reads = ADL2_Adapter_FrameMetrics_Get(_adl, _adapter, 0, out _) == 0;
                ADL2_Adapter_FrameMetrics_Stop(_adl, _adapter, 0);
                return reads;
            }
            catch (EntryPointNotFoundException) { return false; }
        }

        private bool Set(uint device, int value) => Call(SetDevice, device, value) == 1;

        // The driver adds 0x10000 to the value of the devices it knows.
        private int Get(uint device) => Call(GetDevice, device, 0) - 0x10000;

        private int Call(uint method, uint device, int value)
        {
            if (_acpi is not { IsInvalid: false }) return -1;
            var input = new byte[16];
            BitConverter.TryWriteBytes(input.AsSpan(0), method);
            BitConverter.TryWriteBytes(input.AsSpan(4), 8);
            BitConverter.TryWriteBytes(input.AsSpan(8), device);
            BitConverter.TryWriteBytes(input.AsSpan(12), value);
            var output = new byte[16];
            return DeviceIoControl(_acpi, 0x0022240C, input, input.Length, output, output.Length, out _, 0) ? BitConverter.ToInt32(output) : -1;
        }

        private int FindIntegratedGpu()
        {
            // Offsets inside ADL's AdapterInfo.
            const int size = 1572, index = 4, vendor = 276, present = 792, exists = 796, amd = 1002, integrated = 2;
            if (ADL2_Adapter_NumberOfAdapters_Get(_adl, out var count) != 0 || count <= 0) return -1;
            var buffer = Marshal.AllocHGlobal(count * size);
            try
            {
                if (ADL2_Adapter_AdapterInfo_Get(_adl, buffer, count * size) != 0) return -1;
                for (var a = buffer; count-- > 0; a += size)
                {
                    if (Marshal.ReadInt32(a, vendor) != amd || Marshal.ReadInt32(a, present) == 0 || Marshal.ReadInt32(a, exists) == 0) continue;
                    var adapter = Marshal.ReadInt32(a, index);
                    if (ADL2_Adapter_ASICFamilyType_Get(_adl, adapter, out var family, out var valid) == 0 && (family & valid & integrated) != 0) return adapter;
                }
                return -1;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private delegate nint AllocateCallback(int size);

        // Static: the driver keeps calling it, so it must never be collected.
        private static readonly AllocateCallback Allocate = Marshal.AllocCoTaskMem;

        [StructLayout(LayoutKind.Sequential)]
        private struct FpsOutput
        {
            public int Size, AcEnabled, DcEnabled, AcCurrent, DcCurrent, AcMaximum, AcMinimum, DcMaximum, DcMinimum;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FpsInput
        {
            public int Size, Global, AcCurrent, DcCurrent, R0, R1, R2, R3, R4, R5;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

        [DllImport("kernel32.dll")]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Main_Control_Create(AllocateCallback allocate, int connectedOnly, out nint context);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Adapter_NumberOfAdapters_Get(nint context, out int count);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Adapter_AdapterInfo_Get(nint context, nint info, int size);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Adapter_ASICFamilyType_Get(nint context, int adapter, out int family, out int valid);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_FPS_Settings_Get(nint context, int adapter, out FpsOutput settings);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_FPS_Settings_Set(nint context, int adapter, FpsInput settings);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Adapter_FrameMetrics_Start(nint context, int adapter, int screen);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Adapter_FrameMetrics_Get(nint context, int adapter, int screen, out float fps);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_Adapter_FrameMetrics_Stop(nint context, int adapter, int screen);

        [DllImport("atiadlxx.dll")]
        private static extern int ADL2_FPS_Settings_Reset(nint context, int adapter);
    }
}
