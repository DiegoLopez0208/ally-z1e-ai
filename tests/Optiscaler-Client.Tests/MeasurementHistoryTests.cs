using OptiscalerClient.Helpers;
using Xunit;

namespace OptiscalerClient.Tests;

public class MeasurementHistoryTests
{
    private const string Header = "\"Juego\",\"Config\",\"TdpW\",\"Resolucion\",\"Calidad\",\"Modo\",\"FpsPantalla\",\"FpsReales\",\"Fps1PctBajo\",\"WattsConsola\"\r\n";

    private static string Row(string config, double real, double? watts, string tdp = "15", string mode = "", double? shown = null) =>
        FormattableString.Invariant($"\"juego.exe\",\"{config}\",\"{tdp}\",\"1080p\",\"media\",\"{mode}\",\"{shown ?? real}\",\"{real}\",\"30\",\"{watts}\"\r\n");

    [Fact]
    public void UsesTheMedianOfTheRuns()
    {
        var game = Assert.Single(MeasurementHistory.Parse(Header + Row("nativo", 40, 20) + Row("nativo", 90, 22) + Row("nativo", 42, 21)));
        Assert.Equal(new MeasuredConfig("nativo", 42, 42, 30, 21, 3), Assert.Single(game.Configs));
        Assert.Equal("1080p · media · 15 W", game.Conditions);
        Assert.Null(game.Best);
    }

    [Fact]
    public void BestIgnoresGeneratedFrames()
    {
        var game = Assert.Single(MeasurementHistory.Parse(Header + Row("fsr4-int8", 50, 20, mode: "calidad") + Row("xefg-2x", 40, 20, shown: 80)));
        Assert.Equal("fsr4-int8 · calidad", game.Best!.Name);
    }

    [Fact]
    public void TiedFps_PrefersLowerPower()
    {
        var game = Assert.Single(MeasurementHistory.Parse(Header + Row("nativo", 60, 25) + Row("fsr3", 59.5, 18)));
        Assert.Equal("fsr3", game.Best!.Name);
    }

    [Fact]
    public void DifferentTdp_IsNotCompared() =>
        Assert.Equal(2, MeasurementHistory.Parse(Header + Row("nativo", 40, 20) + Row("fsr3", 60, 30, tdp: "25")).Count);

    [Fact]
    public void ReadsFilesFrom020_WithDecimalCommas()
    {
        var game = Assert.Single(MeasurementHistory.Parse("\uFEFF\"Juego\",\"Config\",\"TdpW\",\"FpsPantalla\",\"WattsConsola\"\n\"juego.exe\",\"xefg-2x\",\"15\",\"92,6\",\"\"\n"));
        var config = Assert.Single(game.Configs);
        Assert.Equal((92.6, 46.3, null), (config.Fps, config.RealFps, config.Watts));
    }

    [Theory]
    [InlineData("")]
    [InlineData("basura")]
    [InlineData("\"Juego\",\"FpsPantalla\"\n\"x.exe\",\"NA\"\n")]
    public void InvalidFiles_GiveNothing(string csv) => Assert.Empty(MeasurementHistory.Parse(csv));
}
