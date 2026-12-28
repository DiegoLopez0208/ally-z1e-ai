// OptiScaler Client - A frontend for managing OptiScaler installations
// Copyright (C) 2026 Agustín Montaña (Agustinm28)
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using OptiscalerClient.Services;

namespace OptiscalerClient.Views.Controls;

/// <summary>
/// The art of a game behind the interface, fading from one game to the next. Without a wide background it
/// uses the cover, out of focus. It also gives the window the game's logo and colour (BrGame).
/// </summary>
public sealed class GameBackdrop : Panel
{
    private readonly Image[] _layers = [NewLayer(), NewLayer()];
    private Bitmap? _logo;
    private IImage? _logoShown;
    private string? _shown;
    private bool _ready;
    private int _front;
    private int _request;

    public GameBackdrop()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Children.AddRange(_layers);
    }

    /// <summary>Null while there is no logo to show: the window writes the name instead.</summary>
    public event Action<IImage?>? LogoChanged;

    private static Image NewLayer()
    {
        var image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        return image;
    }

    public async void Show(Game game, GameMetadataService metadata, bool animate)
    {
        var key = game.AppId + "|" + game.Name + "|" + game.CoverImageUrl;
        if (key == _shown)
        {
            // The window may be showing it again from another copy of the library.
            if (_ready) LogoChanged?.Invoke(_logoShown);
            return;
        }
        _ready = false;
        _shown = key;
        var request = ++_request;
        foreach (var layer in _layers)
            layer.Transitions = animate ? [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(350) }] : null;
        try
        {
            // Holding the D-pad runs through many games: only load the one it stops on.
            await Task.Delay(120);
            if (request != _request) return;
            var art = metadata.GetArtAsync(game);
            if (await Task.WhenAny(art, Task.Delay(400)) != art)
            {
                // Downloading: show the cover and the name meanwhile.
                Present(request, await Task.Run(() => Load(null, null, game.CoverImageUrl)));
            }
            var files = await art;
            if (request != _request) return;
            Present(request, await Task.Run(() => Load(files.Hero, files.Logo, game.CoverImageUrl)));
        }
        catch (Exception ex)
        {
            DebugWindow.Log($"[Backdrop] {game.Name}: {ex.Message}");
            if (request == _request) LogoChanged?.Invoke(null);
        }
    }

    private sealed record Images(Bitmap? Background, Bitmap? Logo, PixelRect LogoArea, Color? Tint);

    private static Images Load(string? hero, string? logo, string? cover)
    {
        var background = Decode(hero, 1920);
        var title = Decode(logo, 640);
        if (title != null && !ArtColors.IsReadableOnDark(title))
        {
            title.Dispose();
            title = null;
        }
        // The logo carries the game's own colour; many are white, and then the art decides.
        var tint = (title != null ? ArtColors.Tint(title) : null) ?? (background != null ? ArtColors.Tint(background) : null);
        if (background == null || tint == null)
        {
            using var small = Decode(cover, 300);
            if (small != null)
            {
                tint ??= ArtColors.Tint(small);
                // A few pixels stretched over the screen look like a soft blur and cost nothing to draw.
                background ??= small.CreateScaledBitmap(new PixelSize(12, 18), BitmapInterpolationMode.HighQuality);
            }
        }
        return new Images(background, title, title != null ? ArtColors.DrawnArea(title) : default, tint);
    }

    private static Bitmap? Decode(string? path, int width)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            return Bitmap.DecodeToWidth(file, width);
        }
        catch (Exception ex)
        {
            DebugWindow.Log($"[Backdrop] {Path.GetFileName(path)}: {ex.Message}");
            return null;
        }
    }

    private void Present(int request, Images images)
    {
        if (request != _request)
        {
            images.Background?.Dispose();
            images.Logo?.Dispose();
            return;
        }
        var back = _layers[_front];
        var front = _layers[_front = 1 - _front];
        var old = front.Source as Bitmap;
        front.Source = images.Background;
        old?.Dispose();
        front.Opacity = images.Background != null ? 1 : 0;
        back.Opacity = 0;

        if (TopLevel.GetTopLevel(this) is { } window)
        {
            if (images.Tint is { } tint) window.Resources["BrGame"] = new SolidColorBrush(tint);
            else window.Resources.Remove("BrGame");
        }
        var oldLogo = _logo;
        _logo = images.Logo;
        _logoShown = _logo != null ? new CroppedBitmap(_logo, images.LogoArea) : null;
        _ready = true;
        LogoChanged?.Invoke(_logoShown);
        oldLogo?.Dispose();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _request++;
        _shown = null;
    }
}
