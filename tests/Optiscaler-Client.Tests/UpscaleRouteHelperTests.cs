using Xunit;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;

namespace OptiscalerClient.Tests;

public class UpscaleRouteHelperTests
{
    private static CompatibilityListEntry Entry(CompatibilityStatus status = CompatibilityStatus.Compatible, bool luma = false) =>
        new() { Status = status, IsLumaUnrealEngine = luma };

    [Fact]
    public void NativeUpscaler_WinsOverLuma() =>
        Assert.Equal(UpscaleRoute.Native, UpscaleRouteHelper.Recommend(new Game { FsrVersion = "3.1" }, Entry(luma: true), false));

    [Fact]
    public void AntiCheat_WinsOverEverything() =>
        Assert.Equal(UpscaleRoute.AntiCheat, UpscaleRouteHelper.Recommend(new Game { DlssVersion = "3.7" }, Entry(), true));

    [Fact]
    public void UpscalerAddedByOptiscaler_IsNotNative() =>
        Assert.Equal(UpscaleRoute.Universal, UpscaleRouteHelper.Recommend(
            new Game { FsrVersion = "4.0", FsrViaOptiscaler = true, IsOptiscalerInstalled = true }, null, false));

    [Theory]
    [InlineData(CompatibilityStatus.Compatible, true, UpscaleRoute.Luma)]
    [InlineData(CompatibilityStatus.Compatible, false, UpscaleRoute.Mod)]
    [InlineData(CompatibilityStatus.SingleOsOnly, false, UpscaleRoute.Mod)]
    [InlineData(CompatibilityStatus.Unconfirmed, false, UpscaleRoute.Universal)]
    [InlineData(CompatibilityStatus.NotCompatible, true, UpscaleRoute.Universal)]
    public void NoNativeUpscaler_FollowsTheList(CompatibilityStatus status, bool luma, UpscaleRoute expected) =>
        Assert.Equal(expected, UpscaleRouteHelper.Recommend(new Game(), Entry(status, luma), false));

    [Fact]
    public void UnknownGame_IsUniversal() =>
        Assert.Equal(UpscaleRoute.Universal, UpscaleRouteHelper.Recommend(new Game(), null, false));
}
