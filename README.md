# Ally Z1E AI

Fork de [OptiScaler Client](https://github.com/Optiscaler-Client/Optiscaler-Client) 1.1.0 orientado a la **ROG Ally con Ryzen Z1 Extreme** (Radeon 780M). Instala y configura [OptiScaler](https://github.com/optiscaler/OptiScaler) por juego.

> Proyecto personal en etapa inicial. No está afiliado a OptiScaler, OptiScaler Client, ASUS ni AMD.

## Instalar

1. Bajar `AllyZ1EAI-win-Setup.exe` de [Releases](https://github.com/DiegoLopez0208/ally-z1e-ai/releases/latest).
2. Ejecutarlo. No pide administrador. Como no está firmado, SmartScreen puede avisar: **Más información → Ejecutar de todas formas**.

Las versiones nuevas se bajan solas y se instalan en el próximo arranque.

**No usar OptiScaler en juegos con anti-cheat:** inyecta una DLL y puede causar un baneo.

## Juegos sin FSR, DLSS ni XeSS

La ventana de cada juego muestra la **ruta recomendada**. Si no hay nada que OptiScaler pueda reemplazar, ofrece el [escalador universal](escalador/README.md): agranda el juego con IA desde afuera, sin tocar sus archivos.

## Medir rendimiento

1. Bajar y extraer `medir-fps.zip` del mismo release.
2. Desenchufar la consola y fijar el TDP en Armoury Crate.
3. Con el juego abierto, doble clic en `Medir.cmd` y volver al juego.

Mide 30 segundos y agrega una fila a `Documentos\AllyZ1E-mediciones\resumen.csv`. Los watts son de toda la consola, pantalla incluida.

## Qué cambia respecto del original

- Reconoce las Radeon 740M/760M/780M para los builds FSR 4 SDK INT8.
- Recomienda por juego entre OptiScaler, Luma, un mod o el escalador universal.
- Instalador y actualización automática (Velopack). Solo se publica para Windows.
- Datos en `%AppData%\AllyZ1EAI`, separados del original.

## Plan

- [ ] Medir nativo, FSR 3, FSR 4 INT8 y XeFG a 15 W y 25 W
- [ ] TDP y límite de FPS por juego
- [ ] Optimizador que busque la configuración de menor consumo para un objetivo de FPS
- [ ] Medir el escalador universal en la 780M
- [ ] Overlay con gamepad

## Compilar

Con el SDK de .NET 10: `dotnet build OptiscalerClient.csproj`

## Licencia

[GPL-3.0-or-later](LICENSE). Código original © 2026 Agustín Montaña (Agustinm28) y colaboradores; se puede apoyar su trabajo en [Ko-fi](https://ko-fi.com/agustinm28). El [README original](https://github.com/Optiscaler-Client/Optiscaler-Client#readme) documenta el resto de las funciones y los créditos de terceros.
