using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;
using Xunit;
using Xunit.Abstractions;

namespace OptiscalerClient.AppTests;

public class GameLimiterTests(ITestOutputHelper output)
{
    private sealed class Console_ : ILimitHardware
    {
        public List<string> Calls { get; } = [];
        public bool RefuseFps { get; set; }
        public bool CanLimitPower { get; init; } = true;
        public bool CanLimitFps { get; init; } = true;
        public int? Mode { get; init; } = 1;
        public int Fps { get; set; }
        public int? ReadPowerMode() => Mode;
        public bool SetPower(int watts) { Calls.Add($"{watts} W"); return true; }
        public bool ResetPower(int mode) { Calls.Add($"mode {mode}"); return true; }
        public int ReadFpsLimit() => Fps;
        public bool SetFpsLimit(int fps) { Calls.Add($"{fps} FPS"); if (!RefuseFps) Fps = fps; return !RefuseFps; }
    }

    private readonly Console_ _console = new();
    private readonly List<LimitSnapshot?> _saved = [];
    private DateTime _time = new(2026, 1, 1);
    private bool? _charger = false;

    /// <summary>One character per check: '1' the game is running, '0' it is not, 's' the console slept, 'c' the charger changed.</summary>
    private GameLimiter Limiter(string timeline, Console_? console = null, LimitSnapshot? pending = null)
    {
        var step = 0;
        return new GameLimiter(console ?? _console, _saved.Add, _ => step < timeline.Length && timeline[step] != '0', pending)
        {
            Now = () => _time,
            OnCharger = () => _charger,
            Delay = (time, token) =>
            {
                token.ThrowIfCancellationRequested();
                _time += time;
                step++;
                if (step < timeline.Length && timeline[step] == 's') _time += TimeSpan.FromHours(1);
                if (step < timeline.Length && timeline[step] == 'c') _charger = !_charger;
                return Task.CompletedTask;
            }
        };
    }

    private static Game Limited(int? watts = 15, int? fps = 60) => new() { Name = "Game", PowerLimitWatts = watts, FpsLimit = fps };

    [Fact]
    public async Task AppliesBeforeTheGame_AgainWhenItOpens_AndRestoresAtTheEnd()
    {
        _console.Fps = 90;
        var limiter = Limiter("0011111111");
        Assert.True(limiter.Start(Limited()));
        await limiter.Watching;
        Assert.Equal(["15 W", "60 FPS", "15 W", "15 W", "mode 1", "90 FPS"], _console.Calls);
        Assert.Equal([new LimitSnapshot(1, 90), null], _saved);
    }

    [Fact]
    public async Task ALauncherClosingBeforeTheGameOpens_DoesNotEndTheSession()
    {
        var limiter = Limiter("1001111111");
        limiter.Start(Limited(fps: null));
        await limiter.Watching;
        Assert.Equal(["15 W", "15 W", "15 W", "mode 1"], _console.Calls);
    }

    [Theory]
    [InlineData("11111111s1111111")]
    [InlineData("11111111c1111111")]
    public async Task SleepOrChargerChange_SetsThePowerAgain(string timeline)
    {
        var limiter = Limiter(timeline);
        limiter.Start(Limited(fps: null));
        await limiter.Watching;
        Assert.Equal(["15 W", "15 W", "15 W", "15 W", "15 W", "mode 1"], _console.Calls);
    }

    [Fact]
    public async Task AGameThatNeverOpens_StillRestores()
    {
        var limiter = Limiter("");
        limiter.Start(Limited());
        await limiter.Watching;
        Assert.Equal(["15 W", "60 FPS", "mode 1", "0 FPS"], _console.Calls);
    }

    [Fact]
    public void WithoutLimits_NothingIsTouched()
    {
        Assert.True(Limiter("1").Start(Limited(null, null)));
        Assert.True(Limiter("1", new Console_ { CanLimitPower = false, CanLimitFps = false }).Start(Limited()));
        Assert.Empty(_console.Calls);
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(54)]
    public void PowerOutsideTheSafeRange_IsRefused(int watts)
    {
        var limiter = Limiter("1");
        Assert.False(limiter.Start(Limited(watts, null)));
        limiter.Stop();
        Assert.DoesNotContain($"{watts} W", _console.Calls);
    }

    [Fact]
    public void AfterACrash_ThePreviousLimitsComeBack_AndARefusalIsKept()
    {
        _console.RefuseFps = true;
        var limiter = Limiter("", pending: new LimitSnapshot(2, 0));
        limiter.Restore();
        Assert.Equal([new LimitSnapshot(null, 0)], _saved);
        _console.RefuseFps = false;
        limiter.Restore();
        Assert.Null(_saved[^1]);
        Assert.Equal(["mode 2", "0 FPS", "0 FPS"], _console.Calls);
    }

    [Fact]
    public void GameProcesses_AreMatchedByFolderOrName()
    {
        var game = new Game { InstallPath = @"C:\Games\Elden Ring", ExecutablePath = @"C:\Games\Elden Ring\Game\eldenring.exe" };
        Assert.True(GameProcessHelper.Belongs(game, "start_protected_game", @"c:\games\elden ring\Game\start_protected_game.exe"));
        Assert.True(GameProcessHelper.Belongs(game, "EldenRing", null));
        Assert.False(GameProcessHelper.Belongs(game, "other", @"C:\Games\Elden Ring 2\other.exe"));
        Assert.False(GameProcessHelper.Belongs(new Game(), "other", @"C:\Windows\other.exe"));
    }

    [Fact]
    public void RealHardware_IsOnlyRead()
    {
        var hardware = new AllyLimitHardware();
        output.WriteLine($"power {hardware.CanLimitPower}, mode {hardware.ReadPowerMode()}, FPS readable {hardware.ReadsFps}, offered {hardware.CanLimitFps}, current {hardware.ReadFpsLimit()}");
        output.WriteLine($"self {GameProcessHelper.IsRunning(new Game { InstallPath = System.IO.Path.GetDirectoryName(Environment.ProcessPath)! })}");
        if (!HandheldHelper.IsThisDevice()) Assert.False(hardware.CanLimitPower || hardware.CanLimitFps);
    }
}
