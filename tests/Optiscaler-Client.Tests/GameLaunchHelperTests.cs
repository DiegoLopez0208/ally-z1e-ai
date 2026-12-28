using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using Xunit;

namespace OptiscalerClient.Tests;

public sealed class GameLaunchHelperTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("launch").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Touch(params string[] parts)
    {
        var path = Path.Combine([_folder, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void Steam_UsesTheStoreLink() =>
        Assert.Equal("steam://rungameid/1245620", GameLaunchHelper.Resolve(new Game { AppId = "1245620" }, _folder));

    [Fact]
    public void Steam_WithoutANumericId_FallsBackToTheExecutable()
    {
        var exe = Touch("game.exe");
        Assert.Equal(exe, GameLaunchHelper.Resolve(new Game { AppId = "1\" & calc", ExecutablePath = exe }, _folder));
    }

    [Fact]
    public void Epic_TranslatesTheCatalogIdAndSkipsBrokenManifests()
    {
        File.WriteAllText(Path.Combine(_folder, "a.item"), "{ broken");
        File.WriteAllText(Path.Combine(_folder, "b.item"), """{"CatalogItemId":"abc","AppName":"Fortnite Dev"}""");
        Assert.Equal("com.epicgames.launcher://apps/Fortnite%20Dev?action=launch&silent=true",
            GameLaunchHelper.Resolve(new Game { Platform = GamePlatform.Epic, AppId = "abc" }, _folder));
        Assert.Null(GameLaunchHelper.Resolve(new Game { Platform = GamePlatform.Epic, AppId = "other" }, _folder));
    }

    [Fact]
    public void Xbox_PrefersTheLaunchHelper()
    {
        var helper = Touch("Halo", "Content", "gamelaunchhelper.exe");
        var game = new Game { Platform = GamePlatform.Xbox, InstallPath = Path.Combine(_folder, "Halo"), ExecutablePath = Touch("Halo", "Content", "halo.exe") };
        Assert.Equal(helper, GameLaunchHelper.Resolve(game, _folder));
    }

    [Fact]
    public void MissingExecutable_CannotBeLaunched() =>
        Assert.Null(GameLaunchHelper.Resolve(new Game { Platform = GamePlatform.GOG, ExecutablePath = Path.Combine(_folder, "no.exe") }, _folder));
}
