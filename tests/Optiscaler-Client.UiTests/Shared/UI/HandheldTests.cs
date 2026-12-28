using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using OptiscalerClient.Models;
using OptiscalerClient.Services;
using OptiscalerClient.Tests.Common;
using OptiscalerClient.Views;
using Xunit;

namespace OptiscalerClient.Tests.Shared.UI;

public class HandheldTests
{
    [AvaloniaFact]
    public void Shelf_ShowsVisibleGamesLastPlayedFirst_AndFollowsTheGamepad()
    {
        var main = new MainWindow(new FakeGpuDetectionService(new GpuInfo { Name = "GPU", Vendor = GpuVendor.AMD }));
        var library = (List<Game>)typeof(MainWindow).GetField("_allGames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        library.Clear();
        library.AddRange([
            new Game { Name = "Never" },
            new Game { Name = "Hidden", IsHidden = true, LastPlayed = DateTime.UtcNow },
            new Game { Name = "Old", IsFavorite = true, LastPlayed = DateTime.UtcNow.AddDays(-3) },
            new Game { Name = "Recent", LastPlayed = DateTime.UtcNow.AddHours(-1) },
        ]);

        var handheld = new HandheldWindow(main);
        handheld.Show();
        var shelf = handheld.FindControl<ListBox>("LstShelf")!;
        shelf.Items.Cast<Game>().Select(g => g.Name).Should().Equal("Recent", "Old", "Never");

        handheld.Activate();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        handheld.HandleGamepad(GamepadButton.DPadRight);
        ((Game)shelf.SelectedItem!).Name.Should().Be("Old");
        handheld.HandleGamepad(GamepadButton.R1);
        shelf.Items.Cast<Game>().Select(g => g.Name).Should().Equal(["Old"], because: "R1 opens the favorites, and there is no OptiScaler tab without games");
        handheld.HandleGamepad(GamepadButton.R1);
        shelf.ItemCount.Should().Be(3);
        handheld.HandleGamepad(GamepadButton.ThumbRightRight);
        ((Game)shelf.SelectedItem!).Name.Should().Be("Never", because: "the shelf stops at its end");
        handheld.Close();
    }

    [AvaloniaFact]
    public void ArtColors_UsesTheVividColour_AndIgnoresGreyArt()
    {
        var grey = Enumerable.Repeat(Avalonia.Media.Color.FromRgb(90, 92, 91), 900);
        OptiscalerClient.Helpers.ArtColors.Tint(grey.ToArray()).Should().BeNull();

        var gold = Enumerable.Repeat(Avalonia.Media.Color.FromRgb(200, 150, 20), 124);
        var tint = OptiscalerClient.Helpers.ArtColors.Tint(grey.Concat(gold).ToArray())!.Value.ToHsl();
        tint.H.Should().BeInRange(35, 50);
        tint.L.Should().BeApproximately(0.72, 0.02, because: "dark text goes on top of it");
    }

    private sealed class Limits : OptiscalerClient.Helpers.ILimitHardware
    {
        public bool CanLimitPower => true;
        public bool CanLimitFps => true;
        public bool CanReadFps => true;
        public int Readers { get; private set; }
        public int? ReadPowerMode() => 0;
        public bool SetPower(int watts) => true;
        public bool ResetPower(int mode) => true;
        public int ReadFpsLimit() => 0;
        public bool SetFpsLimit(int fps) => true;
        public void StartReadingFps() => Readers++;
        public double ReadFps() => 58.7;
        public void StopReadingFps() => Readers--;
    }

    [AvaloniaFact]
    public async Task Overlay_ShowsWhileViewIsHeldInAGame_AndChangesItsLimits()
    {
        var limits = new Limits();
        var game = new Game { Name = "Game", PowerLimitWatts = 15 };
        Game? inFront = null;
        var main = new MainWindow(new FakeGpuDetectionService(new GpuInfo { Name = "GPU", Vendor = GpuVendor.AMD }))
        {
            LimitHardware = limits,
            GameInFront = () => inFront
        };
        main.InitializeOverlay();
        var field = typeof(MainWindow).GetField("_overlay", BindingFlags.Instance | BindingFlags.NonPublic)!;
        OverlayWindow? Overlay() => (OverlayWindow?)field.GetValue(main);
        async Task Hold(int milliseconds)
        {
            main.HandleOverlayGamepad(GamepadButton.Back, true);
            await Task.Delay(milliseconds);
        }

        await Hold(800);
        Overlay().Should().BeNull(because: "no game is in front");
        main.HandleOverlayGamepad(GamepadButton.Back, false);

        inFront = game;
        await Hold(100);
        main.HandleOverlayGamepad(GamepadButton.Back, false);
        main.HandleOverlayGamepad(GamepadButton.DPadRight, true);
        Overlay().Should().BeNull(because: "a short press belongs to the game");
        game.PowerLimitWatts.Should().Be(15);

        await Hold(800);
        Overlay()!.FindControl<TextBlock>("TxtFps")!.Text.Should().Be("59");
        limits.Readers.Should().Be(1);
        main.HandleOverlayGamepad(GamepadButton.DPadRight, true);
        main.HandleOverlayGamepad(GamepadButton.DPadRight, false);
        game.PowerLimitWatts.Should().Be(18);
        main.HandleOverlayGamepad(GamepadButton.ThumbRightDown, true);
        main.HandleOverlayGamepad(GamepadButton.ThumbRightRight, true);
        game.FpsLimit.Should().Be(30);

        main.HandleOverlayGamepad(GamepadButton.Back, false);
        Overlay().Should().BeNull();
        limits.Readers.Should().Be(0);
        main.DisposeOverlay();
    }

    [AvaloniaFact]
    public void AutomaticUpscaler_IsOnlyOfferedWhereItIsSafe()
    {
        var main = new MainWindow(new FakeGpuDetectionService(new GpuInfo { Name = "GPU", Vendor = GpuVendor.AMD })) { LimitHardware = new Limits() };
        main.CanTuneGraphics(new Game { IsOptiscalerInstalled = true }).Should().BeTrue();
        main.CanTuneGraphics(new Game()).Should().BeFalse();
        main.CanTuneGraphics(new Game { IsOptiscalerInstalled = true, HasAntiCheat = true }).Should().BeFalse();
        main.CanTuneGraphics(new Game { IsOptiscalerInstalled = true, IsAmdNrBridgeInstalled = true }).Should().BeFalse();
        main.CanTuneGraphics(new Game { IsOptiscalerInstalled = true, FrameGenerationSettings = new() { Route = FrameGenerationRoute.OptiFg } }).Should().BeFalse();
    }
}
