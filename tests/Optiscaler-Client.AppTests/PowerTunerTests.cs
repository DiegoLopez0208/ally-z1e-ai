using System;
using System.Collections.Generic;
using System.Linq;
using OptiscalerClient.Helpers;
using Xunit;
using Xunit.Abstractions;

namespace OptiscalerClient.AppTests;

/// <summary>A made-up game: frames grow with power, up to a cap. It checks the logic, not the console.</summary>
public class PowerTunerTests(ITestOutputHelper output)
{
    private readonly DateTime _start = new(2026, 1, 1);

    /// <param name="needs">Watts the scene needs for 60 FPS at each second.</param>
    private List<(int Watts, double Fps)> Play(PowerTuner tuner, int seconds, Func<int, double> needs, double cap = 60, double noise = 0.01, int from = 0)
    {
        var random = new Random(7);
        var log = new List<(int, double)>();
        for (var s = from; s < from + seconds; s++)
        {
            var fps = Math.Min(cap, 60 * Math.Pow(tuner.Watts / needs(s), 0.7) * (1 + noise * (random.NextDouble() * 2 - 1)));
            log.Add((tuner.Watts, fps));
            tuner.Read(fps, _start.AddSeconds(s));
        }
        output.WriteLine(string.Join(" ", log.Where((_, i) => i % 10 == 0).Select(l => $"{l.Item1}:{l.Item2:0}")));
        return log;
    }

    [Theory]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(17)]
    [InlineData(23)]
    public void SettlesNearTheLowestPowerThatHoldsTheTarget(int needed)
    {
        var log = Play(new PowerTuner(60, 15, 7, 30), 900, _ => needed).Skip(180).ToList();
        Assert.InRange(log.Average(l => l.Watts), needed - 1.2, needed + 1.2);
        Assert.True(log.Count(l => l.Fps < 57) < log.Count * 0.03, $"{log.Count(l => l.Fps < 57)} slow seconds of {log.Count}");
        Assert.True(log.Zip(log.Skip(1)).Count(p => p.First.Watts != p.Second.Watts) < 40, "the limit keeps moving");
    }

    [Fact]
    public void AHeavierScene_GetsPowerInSeconds_AndALighterOneGivesItBack()
    {
        var tuner = new PowerTuner(60, 15, 7, 30);
        var log = Play(tuner, 900, s => s is > 300 and < 600 ? 20 : 10);
        Assert.InRange(log.Skip(301).TakeWhile(l => l.Fps < 57).Count(), 1, 12);
        Assert.InRange(log.Skip(320).Take(270).Average(l => l.Watts), 18, 21.5);
        // It can take up to three minutes: two until it tries again and one to come down.
        Assert.InRange(log.Skip(780).Average(l => l.Watts), 8.5, 12);
    }

    [Fact]
    public void AGameThatPowerCannotSpeedUp_DoesNotStayAtTheMaximum()
    {
        // Its own cap is 60 and the target is 90.
        var log = Play(new PowerTuner(90, 15, 7, 30), 900, _ => 11, cap: 60).Skip(180).ToList();
        Assert.True(log.Average(l => l.Watts) < 13.5, $"{log.Average(l => l.Watts):0.0} W");
        Assert.True(log.Average(l => l.Fps) > 57);
    }

    [Fact]
    public void WhenTheProcessorStopsTheClimbHalfway_ItDoesNotStayAtTheMaximum()
    {
        // More power helps up to 14 W, where the game reaches 50 FPS and no more.
        var log = Play(new PowerTuner(60, 8, 7, 30), 900, _ => 18, cap: 50).Skip(180).ToList();
        Assert.True(log.Average(l => l.Watts) < 17, $"{log.Average(l => l.Watts):0.0} W");
        Assert.True(log.Average(l => l.Fps) > 47.5, $"{log.Average(l => l.Fps):0.0} FPS");
    }

    [Fact]
    public void AfterALockedCutscene_ItGoesBackToTheTarget()
    {
        var tuner = new PowerTuner(60, 15, 7, 30);
        Play(tuner, 90, _ => 12, cap: 30);
        var log = Play(tuner, 300, _ => 18, from: 90);
        Assert.True(log.Skip(80).Average(l => l.Fps) > 57);
    }

    [Fact]
    public void AnImpossibleTarget_UsesTheMaximumItIsAllowed()
    {
        var tuner = new PowerTuner(120, 15, 7, 30) { Max = 25 };
        var log = Play(tuner, 300, _ => 15, cap: 200);
        Assert.All(log, l => Assert.InRange(l.Watts, 7, 25));
        Assert.Equal(25, log[^1].Watts);
    }

    [Fact]
    public void LoadingScreens_ChangeNothing()
    {
        var tuner = new PowerTuner(60, 15, 7, 30);
        for (var s = 0; s < 60; s++) Assert.Equal(15, tuner.Read(s % 2 == 0 ? 0 : double.NaN, _start.AddSeconds(s)));
        Assert.Equal(0, tuner.Readings);
    }
}
