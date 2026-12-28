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
            new Game { Name = "Old", LastPlayed = DateTime.UtcNow.AddDays(-3) },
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
        ((Game)shelf.SelectedItem!).Name.Should().Be("Never", because: "the shelf stops at its end");
        handheld.Close();
    }
}
