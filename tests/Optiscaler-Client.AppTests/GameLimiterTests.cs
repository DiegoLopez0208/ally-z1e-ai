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
        // The limiter calls from its own task too.
        private void Note(string call) { lock (Calls) Calls.Add(call); }
        public bool RefuseFps { get; set; }
        public bool CanLimitPower { get; init; } = true;
        public bool CanLimitFps { get; init; } = true;
        public int? Mode { get; init; } = 1;
        public int Fps { get; set; }
        public bool CanReadFps { get; init; } = true;
        public double Screen { get; set; } = 60;
        public void StartReadingFps() => Note("read");
        public double ReadFps() => Screen;
        public void StopReadingFps() => Note("stop");
        public int? ReadPowerMode() => Mode;
        public bool SetPower(int watts) { Note($"{watts} W"); return true; }
        public bool ResetPower(int mode) { Note($"mode {mode}"); return true; }
        public int ReadFpsLimit() => Fps;
        public bool SetFpsLimit(int fps) { Note($"{fps} FPS"); if (!RefuseFps) Fps = fps; return !RefuseFps; }
    }

    private readonly Console_ _console = new();
    private readonly List<LimitSnapshot?> _saved = [];
    private DateTime _time = new(2026, 1, 1);
    private bool? _charger = false;

    /// <summary>One character per check: '1' the game is running, '0' it is not, 's' the console slept, 'c' the charger changed.</summary>
    private GameLimiter Limiter(string timeline, Console_? console = null, LimitSnapshot? pending = null, Action<AutoPowerResult>? tuned = null, bool inFront = true, Task? gate = null, Action<SessionResult>? measured = null)
    {
        var step = 0;
        return new GameLimiter(console ?? _console, _saved.Add, _ => step < timeline.Length && timeline[step] != '0', pending)
        {
            Now = () => _time,
            IsInFront = _ => inFront,
            Tuned = (_, result) => tuned?.Invoke(result),
            Measured = (_, result) => measured?.Invoke(result),
            OnCharger = () => _charger,
            Delay = (time, token) =>
            {
                token.ThrowIfCancellationRequested();
                _time += time;
                step++;
                if (step < timeline.Length && timeline[step] == 's') _time += TimeSpan.FromHours(1);
                if (step < timeline.Length && timeline[step] == 'c') _charger = !_charger;
                return gate?.WaitAsync(token) ?? Task.CompletedTask;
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
    public async Task Auto_CapsAtTheTarget_LowersThePower_AndReportsTheSession()
    {
        var results = new List<AutoPowerResult>();
        var limiter = Limiter(new string('1', 300), tuned: results.Add);
        limiter.Start(new Game { Name = "Game", PowerLimitWatts = GameLimiter.Auto });
        await limiter.Watching;
        Assert.Equal(["15 W", "60 FPS", "read", "15 W", "13 W"], _console.Calls[..5]);
        Assert.Contains("7 W", _console.Calls);
        Assert.Equal(["stop", "mode 1", "0 FPS"], _console.Calls[^3..]);
        var result = Assert.Single(results);
        Assert.Equal((60, 60d), (result.TargetFps, result.Fps));
        Assert.InRange(result.Watts, 7, 12);
    }

    [Fact]
    public async Task Auto_StartsWhereItEndedLastTime_UnlessTheTargetChanged()
    {
        var game = new Game { PowerLimitWatts = GameLimiter.Auto, FpsLimit = 45, AutoPower = new AutoPowerResult(45, 45, 10.6) };
        var limiter = Limiter("");
        limiter.Start(game);
        await limiter.Watching;
        game.FpsLimit = 60;
        limiter.Start(game);
        await limiter.Watching;
        Assert.Equal(["11 W", "15 W"], _console.Calls.FindAll(c => c.EndsWith('W')));
    }

    [Fact]
    public async Task Auto_IgnoresTheScreenWhileAnotherWindowIsInFront()
    {
        _console.Screen = 5;
        var limiter = Limiter(new string('1', 60), inFront: false);
        limiter.Start(new Game { PowerLimitWatts = GameLimiter.Auto });
        await limiter.Watching;
        Assert.All(_console.Calls.FindAll(c => c.EndsWith('W')), c => Assert.Equal("15 W", c));
    }

    [Fact]
    public void Auto_WithoutAFrameRateToRead_LeavesThePowerAlone()
    {
        var console = new Console_ { CanReadFps = false };
        Assert.True(Limiter("1", console).Start(new Game { PowerLimitWatts = GameLimiter.Auto }));
        Assert.Empty(console.Calls);
    }

    [Fact]
    public async Task ChangingTheLimitsWhilePlaying_KeepsTheFirstOriginals_AndOnlyResetsWhatWasRemoved()
    {
        _console.Fps = 90;
        var playing = new TaskCompletionSource();
        var limiter = Limiter(new string('1', 40), gate: playing.Task);
        var game = Limited();
        limiter.Start(game);
        (game.PowerLimitWatts, game.FpsLimit) = (20, 45);
        limiter.Start(game);
        Assert.Equal(20, limiter.CurrentWatts);
        game.FpsLimit = null;
        limiter.Start(game);
        Assert.Equal(90, _console.Fps);
        playing.SetResult();
        await limiter.Watching;
        Assert.Equal(_console.Calls.Count - 1, _console.Calls.IndexOf("mode 1"));
        Assert.Null(limiter.CurrentWatts);
        Assert.Equal([new LimitSnapshot(1, 90), new LimitSnapshot(1, 90), new LimitSnapshot(1, null), new LimitSnapshot(1, null), null], _saved);
    }

    [Fact]
    public async Task SwitchingFromAutoToAuto_NeverStopsTheNewReadings()
    {
        var playing = new TaskCompletionSource();
        var limiter = Limiter(new string('1', 60), gate: playing.Task);
        var game = new Game { PowerLimitWatts = GameLimiter.Auto };
        limiter.Start(game);
        await Task.Delay(50); // Lets the first one begin to read.
        game.FpsLimit = 45;
        limiter.Start(game);
        playing.SetResult();
        await limiter.Watching;
        var readers = 0;
        foreach (var call in _console.Calls)
        {
            readers += call == "read" ? 1 : call == "stop" ? -1 : 0;
            Assert.InRange(readers, 0, 1);
        }
        Assert.Equal(0, readers);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(15)]
    [InlineData(GameLimiter.Auto)]
    public async Task AutomaticUpscaler_MeasuresTheSession_WithAnyPowerLimit(int? power)
    {
        var results = new List<SessionResult>();
        var choice = new GraphicsChoice(OutputUpscalerBackend.Fsr4, UpscalingQualityPreset.Quality);
        var game = new Game { PowerLimitWatts = power, GraphicsTuning = new GraphicsTuning { Enabled = true, Current = choice, Active = choice } };
        _console.Screen = 48;
        var limiter = Limiter(new string('1', 300), measured: results.Add);
        limiter.Start(game);
        await limiter.Watching;
        Assert.Equal([new SessionResult(choice, 60, power, 48)], results);
        Assert.Contains("60 FPS", _console.Calls);
        Assert.Equal(0, _console.Fps);
        Assert.Single(_console.Calls, "stop");

        game.GraphicsTuning.Active = null; // OptiScaler.ini could not be written.
        results.Clear();
        limiter = Limiter(new string('1', 300), measured: results.Add);
        limiter.Start(game);
        await limiter.Watching;
        Assert.Empty(results);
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
        if (!OperatingSystem.IsWindows()) return; // Windows paths.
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
        hardware.StartReadingFps();
        System.Threading.Thread.Sleep(1500);
        output.WriteLine($"frame rate readable {hardware.CanReadFps}, now {hardware.ReadFps():0.0}");
        hardware.StopReadingFps();
        output.WriteLine($"self {GameProcessHelper.IsRunning(new Game { InstallPath = System.IO.Path.GetDirectoryName(Environment.ProcessPath)! })}");
        if (!HandheldHelper.IsThisDevice()) Assert.False(hardware.CanLimitPower || hardware.CanLimitFps);
    }
}
