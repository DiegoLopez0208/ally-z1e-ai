using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using OptiscalerClient.Services;
using OptiscalerClient.Tests.Common;
using OptiscalerClient.Views;
using Xunit;

namespace OptiscalerClient.Tests.Windows.UI;

[Trait("OS", "Windows")]
/// <summary>
/// Tests for the GPU badge that are specific to Windows.
/// Each test guards itself with an OS check and returns immediately on Linux/macOS,
/// because <c>AvaloniaFactAttribute</c> is sealed and cannot be subclassed.
///
/// Windows-specific scenarios tested here:
/// </summary>
public class GpuBadgeWindowsTests
{
    /// <summary>
    /// WINDOWS-ONLY TEST.
    ///
    /// Given: Windows context + fake NVIDIA GPU.
    /// When:  MainWindow loads.
    /// Then:  Badge text is the GPU name.
    /// </summary>
    [AvaloniaFact]
    public async Task GpuBadge_OnWindows_WithNvidiaGpu_ShowsName()
    {
        if (!OperatingSystem.IsWindows()) return; // skip on Linux/macOS

        // Arrange
        const string gpuName = "NVIDIA GeForce RTX 4080";
        var fakeService = new FakeGpuDetectionService(new GpuInfo
        {
            Name = gpuName,
            Vendor = GpuVendor.NVIDIA,
            VideoMemoryBytes = 16ul * 1024 * 1024 * 1024
        });

        // Act
        var window = new MainWindow(fakeService);
        window.Show();
        var badge = await WaitForGpuBadgeAsync(window);

        // Assert
        badge.Should().NotBeNull();
        badge!.Text.Should().StartWith(gpuName,
            because: "the title bar shows the plain GPU name");
        badge.Text.Should().Contain(gpuName);
    }

    private static async Task<TextBlock?> WaitForGpuBadgeAsync(MainWindow window)
    {
        var deadline = Environment.TickCount64 + 3000;
        TextBlock? badge = null;
        while (Environment.TickCount64 < deadline)
        {
            badge = window.FindControl<TextBlock>("TxtGpuInfo");
            if (badge?.Text is { Length: > 0 } text && !text.Contains("Detecting", StringComparison.OrdinalIgnoreCase))
                return badge;
            await Task.Delay(50);
        }
        return badge;
    }

    /// <summary>
    /// WINDOWS-ONLY TEST.
    ///
    /// Given: Windows context + fake AMD GPU.
    /// When:  MainWindow loads.
    /// Then:  Badge text is the GPU name.
    /// </summary>
    [AvaloniaFact]
    public async Task GpuBadge_OnWindows_WithAmdGpu_ShowsName()
    {
        if (!OperatingSystem.IsWindows()) return; // skip on Linux/macOS

        // Arrange
        const string gpuName = "AMD Radeon RX 7900 XTX";
        var fakeService = new FakeGpuDetectionService(new GpuInfo
        {
            Name = gpuName,
            Vendor = GpuVendor.AMD,
            VideoMemoryBytes = 24ul * 1024 * 1024 * 1024
        });

        // Act
        var window = new MainWindow(fakeService);
        window.Show();
        var badge = await WaitForGpuBadgeAsync(window);

        // Assert
        badge.Should().NotBeNull();
        badge!.Text.Should().StartWith(gpuName,
            because: "the title bar shows the plain GPU name");
        badge.Text.Should().Contain(gpuName);
    }
}
