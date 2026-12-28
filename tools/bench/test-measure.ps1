# SPDX-License-Identifier: GPL-3.0-or-later
# Prueba los calculos de measure.ps1 con datos sinteticos. No necesita admin ni juego.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'measure.ps1')
$fallas = 0
function Assert-Igual($Esperado, $Real, $Nombre) {
    if ($Esperado -eq $Real) { "ok    $Nombre" }
    else { "FALLA $Nombre esperado=$Esperado real=$Real"; $script:fallas++ }
}
# 98 frames de 10.0 ms, 2 de 50.0 ms, 5 descartados (0 y NA): promedio 10.8 ms.
$csv = Join-Path ([IO.Path]::GetTempPath()) "medir-$PID.csv"
$filas = @('Application,msUntilDisplayed,msBetweenDisplayChange')
$filas += 1..98 | ForEach-Object { 'x.exe,12.5,10.0' }
$filas += 1..2 | ForEach-Object { 'x.exe,12.5,50.0' }
$filas += 1..4 | ForEach-Object { 'x.exe,0,0' }
$filas += 'x.exe,NA,NA'
try {
    $filas | Set-Content $csv -Encoding ascii
    # Con coma decimal (es-AR) el parseo no debe romperse.
    [Threading.Thread]::CurrentThread.CurrentCulture = 'es-AR'
    $r = Get-Resumen (Import-Csv $csv)
    Assert-Igual 100 $r.Frames 'ignora frames no mostrados'
    Assert-Igual 92.6 $r.FpsPantalla 'FPS promedio'
    Assert-Igual 20 $r.Fps1PctBajo '1% bajo'
    Assert-Igual 10 $r.FrametimeP50 'mediana'
    Assert-Igual 50 $r.FrametimeP99 'p99'
    Assert-Igual 12.5 $r.MsHastaPantalla 'ms hasta pantalla'
    Assert-Igual $false (Test-Tope60 $r) 'sin tope'
    Assert-Igual $true (Test-Tope60 ([pscustomobject]@{ FpsPantalla = 59.9; FrametimeP50 = 16.68 })) 'detecta tope de 60'
    Assert-Igual 46.3 (Get-Metricas (Import-Csv $csv) 'x.exe' 'xefg-2x').FpsReales 'FG 2x: reales a la mitad'
    Assert-Igual 92.6 (Get-Metricas (Import-Csv $csv) 'x.exe' 'fsr4-int8').FpsReales 'sin FG: reales igual a pantalla'
    # Escalador: 100 cuadros propios a 10 ms y 50 del juego a 20 ms, que no llegan a pantalla.
    $mixto = @('Application,msBetweenPresents,msUntilDisplayed,msBetweenDisplayChange')
    $mixto += 1..100 | ForEach-Object { 'z1e-escalador.exe,10,5,10' }
    $mixto += 1..50 | ForEach-Object { 'juego.exe,20,0,0' }
    $m = Get-Metricas ($mixto | ConvertFrom-Csv) 'juego.exe' 'escalador-rapida'
    Assert-Igual '100/50' "$($m.FpsPantalla)/$($m.FpsReales)" 'escalador: separa pantalla y juego'
    $m = Get-Metricas ($mixto | ConvertFrom-Csv) 'juego.exe' 'scaler-fast'
    Assert-Igual '100/50' "$($m.FpsPantalla)/$($m.FpsReales)" 'escalador: nombre nuevo'
    # Archivo de la 0.2.0, sin columnas nuevas.
    '"Fecha","FpsPantalla","WattsConsola"', '"a","60","15"' | Set-Content "$csv.r" -Encoding UTF8
    Add-Fila "$csv.r" ([pscustomobject]@{ Fecha = 'b'; Resolucion = '1080p'; FpsPantalla = 92.6; WattsConsola = $null })
    Add-Fila "$csv.r" ([pscustomobject]@{ Fecha = 'c'; Resolucion = '720p'; FpsPantalla = 50.5; WattsConsola = 14.2 })
    $h = @(Import-Csv "$csv.r")
    Assert-Igual 'a,b,c' ($h.Fecha -join ',') 'conserva filas viejas'
    Assert-Igual '60,92.6,50.5' ($h.FpsPantalla -join ',') 'punto decimal con Windows en espanol'
    Assert-Igual ',1080p,720p' ($h.Resolucion -join ',') 'agrega columnas nuevas'
    $error1 = $null
    try { Get-Resumen (Import-Csv $csv | Select-Object -First 5) } catch { $error1 = "$_" }
    Assert-Igual $true ($error1 -like 'Only 5 frames*') 'rechaza capturas cortas'
} finally { Remove-Item $csv, "$csv.r" -ErrorAction SilentlyContinue }
if ($fallas) { exit 1 }
