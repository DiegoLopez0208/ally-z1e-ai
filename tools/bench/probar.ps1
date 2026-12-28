# SPDX-License-Identifier: GPL-3.0-or-later
# Prueba los calculos de medir.ps1 con datos sinteticos. No necesita admin ni juego.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'medir.ps1')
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
    $error1 = $null
    try { Get-Resumen (Import-Csv $csv | Select-Object -First 5) } catch { $error1 = "$_" }
    Assert-Igual $true ($error1 -like 'Solo 5 frames*') 'rechaza capturas cortas'
} finally { Remove-Item $csv -ErrorAction SilentlyContinue }
if ($fallas) { exit 1 }
