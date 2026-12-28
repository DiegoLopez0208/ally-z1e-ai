# Ally Z1E AI

[English](README.md)

Lanzador de juegos para la **ROG Ally con Ryzen Z1 Extreme** (Radeon 780M) que además optimiza cada juego. Lista los que tenés en Steam, Epic, GOG, Xbox y otros, los inicia, recomienda un upscaler para cada uno y muestra el rendimiento que mediste. Empezó como fork de [OptiScaler Client](https://github.com/Optiscaler-Client/Optiscaler-Client) 1.1.0 y usa [OptiScaler](https://github.com/optiscaler/OptiScaler).

La app abre en inglés; el español se elige en **Settings → Application Language**.

> Proyecto personal en etapa inicial. No está afiliado a OptiScaler, OptiScaler Client, ASUS ni AMD.

## Instalar

1. Bajar `AllyZ1EAI-Installer.exe` de [Releases](https://github.com/DiegoLopez0208/ally-z1e-ai/releases/latest).
2. Ejecutarlo. No pide administrador. Como no está firmado, SmartScreen puede avisar: **Más información → Ejecutar de todas formas**.

Las versiones nuevas se bajan solas y se instalan en el próximo arranque.

**No usar OptiScaler en juegos con anti-cheat:** inyecta una DLL y puede causar un baneo.

## Dos modos

- **Portátil:** pantalla completa, para mando o pantalla táctil. A juega, X optimiza, Y abre el historial de rendimiento, B pasa al modo escritorio. L1 y R1 cambian de pestaña (todos, favoritos, OptiScaler) y el stick derecho salta de a cinco juegos. Las consolas arrancan en este modo.
- **Escritorio:** la biblioteca completa y todos los ajustes. Se cambia con el botón **Modo portátil** o con el botón Vista del mando.

La app recuerda el último modo elegido.

## Límites de energía y FPS

Cada juego puede tener su límite de energía (TDP, de 7 a 30 W, solo ROG Ally) y de FPS (de 30 a 120, consolas con GPU AMD). En modo portátil se llega con la cruceta hacia arriba y se cambian con izquierda y derecha; en modo escritorio están al lado de **Jugar**. En una PC que no es consola no aparecen.

Se aplican al iniciar el juego desde esta app y se deshacen al cerrarlo, así que hay que dejar la app abierta mientras jugás. Usan los drivers de ASUS y AMD, sin permisos de administrador y sin tocar el juego.

- Si usás el modo **Manual** de Armoury Crate, sus watts no se pueden leer: al terminar la consola vuelve al modo Manual, pero quizás tengas que poner tus watts otra vez.
- Cambiar el modo en Armoury Crate mientras jugás reemplaza el límite del juego (con **Auto**, hasta su próximo cambio).

### Energía automática

Elegí **Auto** como límite de energía y la app busca el más bajo que sostiene el límite de FPS del juego (60 si no tiene). Lee los FPS del driver de AMD cada segundo: si el juego se frena, sube el límite en unos segundos; si sostiene el objetivo, lo baja de a poco. Si más energía no da más cuadros, deja de subirla. Llega a 30 W enchufada y a 25 W con batería.

Solo cambia la energía, no los gráficos del juego ni el upscaler. Para saber cuánto puede bajar deja caer unos cuadros por un momento, como mucho cada uno o dos minutos. Con generación de cuadros, el driver puede contar también los generados.

### Upscaler automático

En los juegos con OptiScaler instalado, poné **Upscaler** en **Auto** y activá DLSS, FSR o XeSS en las opciones del propio juego. La app busca la mejor imagen que llega al límite de FPS del juego (60 si no tiene):

1. Empieza con FSR 4 en Quality, o XeSS si no están instalados los archivos de FSR 4.
2. Al cerrar el juego compara el promedio de FPS con el objetivo. Si no llegó, la próxima partida usa algo más liviano: Balanced, Performance y después FSR 3.
3. Si con menos píxeles no hay más FPS, el límite es el procesador y vuelve a la mejor imagen. Después de varias partidas buenas, prueba de nuevo la imagen mejor.

OptiScaler lee su configuración al abrir el juego, así que hay un cambio por partida, y solo cuentan las iniciadas con **Jugar** y de al menos dos minutos. Los menús también cuentan, así que jugá una partida normal. Aprende por separado para cada objetivo de FPS y límite de energía. Al apagarlo vuelve la configuración que tenías.

No se ofrece con anti-cheat ni con generación de cuadros. No cambia las opciones gráficas del juego y no usa los resultados del script de medición.

### Overlay

En la consola, mantené **View** medio segundo en cualquier juego de tu biblioteca para ver los FPS, el límite de energía en uso, la batería y la hora. Mientras lo mantenés, la cruceta o el stick derecho cambian los límites; se aplican al instante y quedan guardados para ese juego. La app tiene que estar abierta, pero el juego se puede iniciar desde cualquier lado.

Es una ventana común encima del juego: no se carga nada dentro de él, así que no afecta al anti-cheat. Eso tiene dos consecuencias:

- Usá el juego en modo ventana o sin bordes. Sobre pantalla completa exclusiva puede no verse.
- El juego también recibe esos botones. View puede abrir el mapa, por ejemplo; el stick derecho suele mover solo la cámara.

## Juegos sin FSR, DLSS ni XeSS

La ventana de cada juego muestra la **ruta recomendada**. Si no hay nada que OptiScaler pueda reemplazar, ofrece el [escalador universal](escalador/README.md): agranda el juego con IA desde afuera, sin tocar sus archivos.

## Medir rendimiento

1. Desenchufar la consola y fijar el TDP en Armoury Crate.
2. Con el juego abierto, entrar a **Historial de rendimiento → Nueva medición** y completar los datos.
3. Volver al juego y repetir siempre el mismo recorrido.

Mide 30 segundos y agrega una fila a `Documentos\AllyZ1E-mediciones\resumen.csv`. Conviene hacer 3 corridas por tecnología: el historial muestra la mediana.

- **FPS reales** son los que calcula el juego. Con generación de cuadros se obtienen dividiendo por el factor (2x); con el escalador universal se miden.
- **Mejor rendimiento** compara FPS reales y, si empatan, watts. No juzga calidad de imagen.
- Los watts son de toda la consola, pantalla incluida.

Sin la app: `measure-fps.zip`, en el mismo release.

## Qué cambia respecto del original

- Lanzador con modo portátil y modo escritorio.
- Reconoce las Radeon 740M/760M/780M para los builds FSR 4 SDK INT8.
- Recomienda por juego entre OptiScaler, Luma, un mod o el escalador universal.
- Historial de rendimiento medido en tu propia consola.
- Instalador propio y actualización automática (Velopack). Solo se publica para Windows.
- Datos en `%AppData%\AllyZ1EAI`, separados del original.

## Plan

- [ ] Medir nativo, FSR 3, FSR 4 INT8 y XeFG a 15 W y 25 W
- [x] TDP y límite de FPS por juego
- [x] Energía automática para un objetivo de FPS
- [x] Overlay para el mando
- [x] Upscaler y calidad automáticos
- [ ] Medir el escalador universal en la 780M

## Compilar

Con el SDK de .NET 10: `dotnet build OptiscalerClient.csproj`. [CLAUDE.md](CLAUDE.md) describe el resto del repositorio y sus pruebas.

## Licencia

[GPL-3.0-or-later](LICENSE). Código original © 2026 Agustín Montaña (Agustinm28) y colaboradores; se puede apoyar su trabajo en [Ko-fi](https://ko-fi.com/agustinm28). El [README original](https://github.com/Optiscaler-Client/Optiscaler-Client#readme) documenta el resto de las funciones y los créditos de terceros. El control de energía y FPS sigue a [G-Helper](https://github.com/seerge/g-helper) (GPL-3.0). Tipografía: [Sofia Sans](assets/fonts/OFL.txt), SIL Open Font License.
