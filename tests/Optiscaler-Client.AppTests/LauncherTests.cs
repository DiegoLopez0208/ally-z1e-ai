using System;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Views;
using Xunit;

namespace OptiscalerClient.AppTests;

public class LauncherTests
{
    [Theory]
    [InlineData("ROG Ally RC71L_RC71L", true)]
    [InlineData("ROG Ally X RC72LA", true)]
    [InlineData("Legion Go 8APU1", true)]
    [InlineData("ROG Strix G15", false)]
    [InlineData(null, false)]
    public void OnlyConsolesStartInHandheldMode(string? product, bool expected) =>
        Assert.Equal(expected, HandheldHelper.IsHandheld(product));

    [Fact]
    public void BestMeasurement_MatchesTheExecutableAndPicksTheFastest()
    {
        var measured = new[]
        {
            new MeasuredGame("other", "1080p", [new MeasuredConfig("native", 200, 200, 1, null, 1)]),
            new MeasuredGame("eldenring", "1080p", [new MeasuredConfig("native", 41, 41, 30, 25, 3), new MeasuredConfig("fsr4-int8", 57, 57, 44, 25, 3)]),
        };
        var game = new Game { Name = "Elden Ring", ExecutablePath = System.IO.Path.Combine("x", "EldenRing.exe") };

        Assert.Equal("fsr4-int8", MainWindow.BestMeasurement(measured, game)?.Config.Name);
        Assert.Null(MainWindow.BestMeasurement(measured, new Game { ExecutablePath = "nothing.exe" }));
    }
}
