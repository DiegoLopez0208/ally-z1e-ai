# OptiScaler Client - Z1 Extreme fork
# SPDX-License-Identifier: GPL-3.0-or-later
<#
.SYNOPSIS
  Mide FPS, frametime y consumo de un juego en la ROG Ally.
.EXAMPLE
  .\medir.ps1 -Proceso eldenring.exe -Config fsr4-int8 -Tdp 15 -Resolucion 1080p -Calidad media -Modo calidad
.NOTES
  Ejecutar en PowerShell como administrador. El TDP no se cambia desde aca:
  se fija antes en Armoury Crate y -Tdp solo lo anota.
  Para medir watts, desenchufar el cargador.
#>
[CmdletBinding()]
param(
    [string]$Proceso,
    [ValidatePattern('^[\w-]*$')][string]$Config,
    [ValidateRange(0, 35)][int]$Tdp,
    [string]$Resolucion,
    [string]$Calidad,
    [string]$Modo,
    [ValidateRange(5, 300)][int]$Segundos = 30,
    [ValidateRange(0, 60)][int]$Espera = 10,
    [string]$Salida,
    [switch]$Guiado
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$PmUrl = 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe'
$PmHash = '809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A'
$Escalador = 'z1e-escalador.exe'
$PmExe = Join-Path $env:LOCALAPPDATA 'AllyZ1E-Medir\PresentMon-2.6.1-x64.exe'

function Get-Percentil([double[]]$Ordenados, [double]$P) {
    $i = [int][Math]::Ceiling($P * $Ordenados.Count) - 1
    $Ordenados[[Math]::Max(0, [Math]::Min($i, $Ordenados.Count - 1))]
}

function Get-Columna($Filas, [string]$Nombre) {
    # El CSV usa punto decimal: convertir siempre con cultura invariante.
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $v = 0.0
    foreach ($f in $Filas) {
        $p = $f.PSObject.Properties[$Nombre]
        if ($p -and [double]::TryParse([string]$p.Value, [Globalization.NumberStyles]::Float, $inv, [ref]$v) -and $v -gt 0) { $v }
    }
}

function Get-Resumen($Filas) {
    # MsBetweenDisplayChange incluye los frames generados que llegan a pantalla.
    $ms = [double[]]@(Get-Columna $Filas 'MsBetweenDisplayChange')
    if ($ms.Count -lt 30) { throw "Solo $($ms.Count) frames mostrados. El juego estaba visible y en primer plano?" }
    [Array]::Sort($ms)
    $prom = ($ms | Measure-Object -Average).Average
    $lat = @(Get-Columna $Filas 'MsUntilDisplayed')
    [pscustomobject]@{
        Frames          = $ms.Count
        FpsPantalla     = [Math]::Round(1000 / $prom, 1)
        Fps1PctBajo     = [Math]::Round(1000 / (Get-Percentil $ms 0.99), 1)
        FrametimeP50    = [Math]::Round((Get-Percentil $ms 0.50), 2)
        FrametimeP99    = [Math]::Round((Get-Percentil $ms 0.99), 2)
        MsHastaPantalla = $(if ($lat.Count) { [Math]::Round(($lat | Measure-Object -Average).Average, 2) } else { $null })
    }
}

function Get-FactorFg([string]$Config) {
    # "xefg-2x" muestra 2 cuadros por cada uno que calcula el juego.
    if ($Config -match '-(\d)x$') { [int]$Matches[1] } else { 1 }
}

function Get-FpsPresentados($Filas) {
    $ms = @(Get-Columna $Filas 'MsBetweenPresents')
    if ($ms.Count -lt 30) { throw "Solo $($ms.Count) frames del juego." }
    [Math]::Round(1000 / ($ms | Measure-Object -Average).Average, 1)
}

function Get-Metricas($Filas, [string]$Proceso, [string]$Config) {
    # Con el escalador se ve su ventana, no la del juego: pantalla y juego se miden por separado.
    if ($Config -like 'escalador-*') {
        $r = Get-Resumen @($Filas | Where-Object { $_.Application -eq $Escalador })
        $real = Get-FpsPresentados @($Filas | Where-Object { $_.Application -eq $Proceso })
    } else {
        $r = Get-Resumen $Filas
        $real = [Math]::Round($r.FpsPantalla / (Get-FactorFg $Config), 1)
    }
    $r | Add-Member FpsReales $real -PassThru
}

function Add-Fila([string]$Ruta, $Fila) {
    # Punto decimal siempre: Export-Csv usa el idioma de Windows.
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $nueva = [ordered]@{}
    foreach ($p in $Fila.PSObject.Properties) { $nueva[$p.Name] = [Convert]::ToString($p.Value, $inv) }
    $nueva = [pscustomobject]$nueva
    if (Test-Path $Ruta) {
        $viejas = @(Import-Csv $Ruta)
        $faltan = @($nueva.PSObject.Properties.Name | Where-Object { $viejas.Count -and $viejas[0].PSObject.Properties.Name -notcontains $_ })
        if ($faltan.Count) {
            # Archivo de una version anterior: se le agregan las columnas nuevas, vacias.
            $viejas | Select-Object -Property $nueva.PSObject.Properties.Name | Export-Csv "$Ruta.tmp" -NoTypeInformation -Encoding UTF8
            Move-Item "$Ruta.tmp" $Ruta -Force
        }
    }
    $nueva | Export-Csv $Ruta -Append -NoTypeInformation -Encoding UTF8
}

function Test-Tope60($Resumen) {
    # Elden Ring y otros limitan a 60 FPS: ahi los FPS empatan y solo se comparan los watts.
    [Math]::Abs($Resumen.FpsPantalla - 60) -le 1 -and [Math]::Abs($Resumen.FrametimeP50 - 16.67) -le 0.3
}

function Get-Watts {
    # Consumo total de la consola (pantalla incluida), no solo del APU.
    try {
        $b = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus -ErrorAction Stop)[0]
        if ($b.Discharging -and $b.DischargeRate -gt 0) { return $b.DischargeRate / 1000.0 }
    } catch { Write-Verbose "Bateria: $_" }
    $null
}

# Cargado con ". .\medir.ps1" solo define las funciones (lo usa probar.ps1).
if ($MyInvocation.InvocationName -eq '.') { return }

if (-not $Salida) { $Salida = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AllyZ1E-mediciones' }
if ($Guiado) {
    $lista = @(Get-Process | Where-Object { $_.MainWindowTitle -and $_.Id -ne $PID } | Sort-Object WorkingSet64 -Descending | Select-Object -First 9)
    if (-not $lista.Count) { throw 'No hay ventanas abiertas. Abrir el juego primero.' }
    for ($i = 0; $i -lt $lista.Count; $i++) { Write-Host "$($i + 1)) $($lista[$i].ProcessName) - $($lista[$i].MainWindowTitle)" }
    $n = [int](Read-Host 'Numero del juego')
    if ($n -lt 1 -or $n -gt $lista.Count) { throw 'Numero fuera de la lista.' }
    $Proceso = $lista[$n - 1].ProcessName + '.exe'
    $opciones = 'nativo', 'fsr3', 'fsr4-int8', 'xess', 'xefg-2x', 'fsrfg-2x', 'escalador-rapida', 'escalador-calidad'
    for ($i = 0; $i -lt $opciones.Count; $i++) { Write-Host "$($i + 1)) $($opciones[$i])" }
    $n = [int](Read-Host 'Que estas probando')
    if ($n -lt 1 -or $n -gt $opciones.Count) { throw 'Numero fuera de la lista.' }
    $Config = $opciones[$n - 1]
    if ($Config -ne 'nativo' -and $Config -notlike 'escalador-*') {
        $Modo = Read-Host 'Modo del upscaler (calidad, equilibrado, rendimiento, nativo)'
    }
    $Resolucion = Read-Host 'Resolucion que ves en pantalla (ej. 1080p)'
    $Calidad = Read-Host 'Calidad grafica del juego (ej. media)'
    $Tdp = [int](Read-Host 'TDP puesto en Armoury Crate (W)')
}
if (-not $Proceso -or -not $Config -or $Tdp -lt 5) {
    throw 'Uso: .\medir.ps1 -Proceso juego.exe -Config nativo -Tdp 15'
}
$id = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $id.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Abrir PowerShell como administrador: PresentMon lo necesita.'
}
if (-not (Get-Process -Name ($Proceso -replace '\.exe$', '') -ErrorAction SilentlyContinue)) {
    throw "No esta corriendo $Proceso"
}
$conEscalador = $Config -like 'escalador-*'
if ($conEscalador -and -not (Get-Process -Name ($Escalador -replace '\.exe$', '') -ErrorAction SilentlyContinue)) {
    throw 'El escalador no esta abierto. Activarlo sobre el juego antes de medir.'
}
if (-not (Test-Path $PmExe)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    New-Item -ItemType Directory -Force (Split-Path $PmExe) | Out-Null
    Invoke-WebRequest $PmUrl -OutFile $PmExe -UseBasicParsing
}
if ((Get-FileHash $PmExe -Algorithm SHA256).Hash -ne $PmHash) {
    throw "Hash inesperado en $PmExe. Borrarlo y reintentar."
}

New-Item -ItemType Directory -Force $Salida | Out-Null
$marca = Get-Date -Format 'yyyyMMdd-HHmmss'
$csv = Join-Path $Salida "$marca-$Config-${Tdp}W.csv"
$gpu = Get-CimInstance Win32_VideoController | Select-Object -First 1

Write-Host "Volve al juego. Empieza en $Espera s y dura $Segundos s."
$argumentos = $(if ($conEscalador) { "--process_name $Escalador " }) + "--process_name `"$Proceso`" --output_file `"$csv`" --delay $Espera --timed $Segundos " +
    '--terminate_after_timed --no_console_stats --v1_metrics --session_name AllyZ1EBench --stop_existing_session'
$pm = Start-Process $PmExe -ArgumentList $argumentos -PassThru -WindowStyle Hidden
$null = $pm.Handle   # sin esto ExitCode queda vacio en PowerShell 5.1

$watts = @()
$inicio = (Get-Date).AddSeconds($Espera)
$limite = $inicio.AddSeconds($Segundos + 20)
while (-not $pm.HasExited -and (Get-Date) -lt $limite) {
    Start-Sleep -Seconds 1
    if ((Get-Date) -ge $inicio) { $w = Get-Watts; if ($null -ne $w) { $watts += $w } }
}
if (-not $pm.HasExited) { $pm.Kill(); throw 'PresentMon no termino a tiempo.' }
if ($pm.ExitCode -ne 0) { throw "PresentMon fallo con codigo $($pm.ExitCode)" }
if (-not (Test-Path $csv)) { throw 'PresentMon no capturo frames.' }

$r = Get-Metricas @(Import-Csv $csv) $Proceso $Config
$wProm = $(if ($watts.Count) { [Math]::Round(($watts | Measure-Object -Average).Average, 1) } else { $null })
$fila = [pscustomobject]@{
    Fecha = $marca; Juego = $Proceso; Config = $Config; TdpW = $Tdp
    Resolucion = $Resolucion; Calidad = $Calidad; Modo = $Modo
    FpsPantalla = $r.FpsPantalla; FpsReales = $r.FpsReales; Fps1PctBajo = $r.Fps1PctBajo
    FrametimeP50 = $r.FrametimeP50; FrametimeP99 = $r.FrametimeP99
    MsHastaPantalla = $r.MsHastaPantalla; WattsConsola = $wProm
    FpsPorWatt = $(if ($wProm) { [Math]::Round($r.FpsPantalla / $wProm, 2) } else { $null })
    Gpu = $gpu.Name; Driver = $gpu.DriverVersion; Frames = $r.Frames
}
Add-Fila (Join-Path $Salida 'resumen.csv') $fila
$fila | Format-List
Write-Host "Guardado en $Salida"
if (Test-Tope60 $r) { Write-Warning 'Clavado en 60 FPS: hay un limite activo. Comparar watts, o bajar el TDP hasta que no llegue a 60.' }
if ($null -eq $wProm) { Write-Warning 'Sin watts: la consola estaba enchufada o la bateria no informa consumo.' }
