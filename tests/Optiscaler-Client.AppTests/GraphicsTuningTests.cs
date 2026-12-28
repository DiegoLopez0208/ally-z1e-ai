using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;
using OptiscalerClient.Services.Installation;
using Xunit;

namespace OptiscalerClient.AppTests;

public class GraphicsTuningTests
{
    private static readonly GraphicsChoice Fsr4Quality = new(OutputUpscalerBackend.Fsr4, UpscalingQualityPreset.Quality);
    private static readonly GraphicsChoice Fsr4Balanced = new(OutputUpscalerBackend.Fsr4, UpscalingQualityPreset.Balanced);
    private static readonly GraphicsChoice Fsr4Performance = new(OutputUpscalerBackend.Fsr4, UpscalingQualityPreset.Performance);
    private static readonly GraphicsChoice Fsr3Balanced = new(OutputUpscalerBackend.Fsr3, UpscalingQualityPreset.Balanced);
    private static readonly GraphicsChoice Fsr3Performance = new(OutputUpscalerBackend.Fsr3, UpscalingQualityPreset.Performance);

    private static List<GraphicsChoice> Play(GraphicsTuning tuning, int sessions, Func<GraphicsChoice, double> fps, int target = 60, int? power = 15)
    {
        var played = new List<GraphicsChoice>();
        for (var i = 0; i < sessions; i++)
        {
            var choice = tuning.Next(target, power);
            played.Add(choice);
            tuning.Record(choice, target, power, Math.Min(target, fps(choice)));
        }
        return played;
    }

    private static double Typical(GraphicsChoice c) => c == Fsr4Quality ? 48 : c == Fsr4Balanced ? 53 : c == Fsr4Performance ? 59 : 65;

    [Fact]
    public void GoesDownUntilTheTargetHolds_AndTriesTheBetterImageNowAndThen()
    {
        var played = Play(new GraphicsTuning { HasFsr4 = true }, 13, Typical);
        Assert.Equal([Fsr4Quality, Fsr4Balanced, Fsr4Performance, Fsr4Performance, Fsr4Performance], played.Take(5));
        Assert.Equal(Fsr4Balanced, played[5]);
        // It failed twice in a row: the next try takes twice as long.
        Assert.Equal(Enumerable.Repeat(Fsr4Performance, 6), played.Skip(6).Take(6));
        Assert.Equal(Fsr4Balanced, played[12]);
    }

    [Fact]
    public void AGoodResultStays() =>
        Assert.All(Play(new GraphicsTuning { HasFsr4 = true }, 6, _ => 60), c => Assert.Equal(Fsr4Quality, c));

    [Fact]
    public void OneHeavySession_IsForgottenWhenTheBetterImageHoldsAgain()
    {
        var tuning = new GraphicsTuning { HasFsr4 = true };
        tuning.Record(Fsr4Quality, 60, 15, 50);
        var played = Play(tuning, 6, _ => 60);
        Assert.Equal([Fsr4Balanced, Fsr4Balanced, Fsr4Balanced, Fsr4Quality, Fsr4Quality, Fsr4Quality], played);
    }

    [Fact]
    public void WhenTheProcessorIsTheLimit_ItKeepsTheBestImage()
    {
        var played = Play(new GraphicsTuning { HasFsr4 = true }, 5, _ => 41);
        Assert.Equal([Fsr4Quality, Fsr4Balanced, Fsr4Quality, Fsr4Quality, Fsr4Quality], played);
    }

    [Fact]
    public void WhenNothingReachesTheTarget_ItUsesTheFastest()
    {
        var fps = new Dictionary<GraphicsChoice, double>
        {
            [Fsr4Quality] = 30, [Fsr4Balanced] = 33, [Fsr4Performance] = 38, [Fsr3Balanced] = 37, [Fsr3Performance] = 45
        };
        var played = Play(new GraphicsTuning { HasFsr4 = true }, 7, c => fps[c]);
        Assert.Equal(fps.Keys, played.Take(5));
        Assert.All(played.Skip(5), c => Assert.Equal(Fsr3Performance, c));
    }

    [Fact]
    public void EachTargetAndPowerLimit_LearnsOnItsOwn()
    {
        var tuning = new GraphicsTuning { HasFsr4 = true };
        Play(tuning, 4, Typical);
        Assert.Equal(Fsr4Quality, tuning.Next(40, 15));
        Assert.Equal(Fsr4Quality, tuning.Next(60, 25));
        Assert.Equal(Fsr4Performance, tuning.Next(60, 15));
    }

    [Fact]
    public void WithoutFsr4_ItStartsWithXess() =>
        Assert.Equal(new GraphicsChoice(OutputUpscalerBackend.XeSS, UpscalingQualityPreset.Quality), new GraphicsTuning().Next(60, null));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WritesTheChoice_AndPutsTheIniBackExactly(bool fsr4)
    {
        var folder = Directory.CreateTempSubdirectory("tuning").FullName;
        try
        {
            var path = Path.Combine(folder, "OptiScaler.ini");
            File.WriteAllText(path, "[Upscalers]\r\nDx11Upscaler=auto\r\nDx12Upscaler=xess\r\nVulkanUpscaler=auto\r\n\r\n[UpscaleRatio]\r\nUpscaleRatioOverrideEnabled=true\r\nUpscaleRatioOverrideValue=1.4\r\n\r\n" +
                                    $"[FSR]\r\nUpscalerIndex=0\r\nFsr4ForceModel={(fsr4 ? "2" : "auto")}\r\n\r\n[Menu]\r\nScale=1.5\r\n");
            var before = File.ReadAllText(path);
            var game = new Game { Name = "Game", InstallPath = folder, ExecutablePath = Path.Combine(folder, "game.exe"), IsOptiscalerInstalled = true, GraphicsTuning = new GraphicsTuning { Enabled = true } };
            var service = AppServices.Installations;

            service.ApplyTunedGraphics(game, 60);
            var ini = InstallationIniEditor.ReadIni(path);
            Assert.Equal(fsr4 ? ("fsr31", "0", "1.5") : ("xess", "auto", "1.5"), (ini["Upscalers|Dx12Upscaler"], ini["FSR|UpscalerIndex"], ini["UpscaleRatio|UpscaleRatioOverrideValue"]));
            Assert.Equal("1.5", ini["Menu|Scale"]);

            game.GraphicsTuning.Record(game.GraphicsTuning.Active!, 60, null, 40);
            // The app was closed in between.
            game = JsonSerializer.Deserialize<Game>(JsonSerializer.Serialize(game))!;
            Assert.Null(game.GraphicsTuning!.Active);
            service.ApplyTunedGraphics(game, 60);
            Assert.Equal("1.7", InstallationIniEditor.ReadIni(path)["UpscaleRatio|UpscaleRatioOverrideValue"]);

            game.GraphicsTuning.Enabled = false;
            service.RestoreTunedGraphics(game);
            Assert.Equal(before, File.ReadAllText(path));
            Assert.Null(game.OutputUpscalerSettings);
            Assert.Null(game.UpscalingQualitySettings);
            Assert.Null(game.GraphicsTuning.Current);
            Assert.Single(game.GraphicsTuning.Results);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void FrameGenerationOrAMissingIni_ChangeNothing()
    {
        var folder = Directory.CreateTempSubdirectory("tuning").FullName;
        try
        {
            var path = Path.Combine(folder, "OptiScaler.ini");
            var game = new Game { InstallPath = folder, IsOptiscalerInstalled = true, GraphicsTuning = new GraphicsTuning { Enabled = true } };
            Assert.Throws<FileNotFoundException>(() => AppServices.Installations.ApplyTunedGraphics(game, 60));
            Assert.False(File.Exists(path));
            File.WriteAllText(path, "[FrameGen]\r\nEnabled=true\r\n");
            Assert.Throws<InvalidOperationException>(() => AppServices.Installations.ApplyTunedGraphics(game, 60));
            Assert.Equal("[FrameGen]\r\nEnabled=true\r\n", File.ReadAllText(path));
            Assert.Null(game.GraphicsTuning.Active);
        }
        finally { Directory.Delete(folder, true); }
    }
}
