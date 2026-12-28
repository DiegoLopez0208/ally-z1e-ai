using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using OptiscalerClient.Views;
using Xunit;

namespace OptiscalerClient.Tests.Windows.UI;

[Trait("OS", "Windows")]
public class MeasurementHistoryWindowTests
{
    [AvaloniaFact]
    public void ShowsMeasuredGames_AndTheEmptyMessageWithoutData()
    {
        var folder = Directory.CreateTempSubdirectory("medidas").FullName;
        try
        {
            var empty = new MeasurementHistoryWindow(null, folder);
            empty.Show();
            empty.FindControl<TextBlock>("TxtEmpty")!.IsVisible.Should().BeTrue();
            empty.Close();

            File.WriteAllText(Path.Combine(folder, "resumen.csv"),
                "Juego,Config,TdpW,Resolucion,Calidad,Modo,FpsPantalla,FpsReales,Fps1PctBajo,WattsConsola\n" +
                "juego.exe,nativo,15,1080p,media,,38.2,38.2,29.1,24.3\n" +
                "juego.exe,fsr4-int8,15,1080p,media,calidad,51.4,51.4,40.2,24.8\n" +
                "juego.exe,xefg-2x,15,1080p,media,calidad,82.6,41.3,61.0,25.1\n");
            var window = new MeasurementHistoryWindow(null, folder);
            window.Show();
            window.FindControl<TextBlock>("TxtEmpty")!.IsVisible.Should().BeFalse();
            var card = window.FindControl<ItemsControl>("LstGames")!.Items.Cast<MeasurementHistoryWindow.Card>().Should().ContainSingle().Subject;
            card.Rows.Should().HaveCount(3);
            card.Verdict.Should().Contain("fsr4-int8");
            card.FewRuns.Should().BeTrue();
            window.Close();
        }
        finally { Directory.Delete(folder, true); }
    }
}
