# Escalador universal

Agranda la ventana de un juego a pantalla completa con una red neuronal chica. Sirve para juegos sin FSR, DLSS ni XeSS. Captura la ventana desde afuera: no inyecta DLL ni modifica archivos.

## Usar

1. Poner el juego en **modo ventana a 1280x720**. En pantalla completa no funciona.
2. Abrir `z1e-escalador.exe`. Queda en la bandeja del sistema.
3. Con el juego adelante, mantener **Vista + R3** medio segundo, o `Ctrl+Alt+U`. Lo mismo para apagarlo.

Desde el icono de la bandeja se elige el modo. `Ctrl+Alt+C` compara: izquierda sin IA, derecha con IA.

## Límites

- **Pensado para jugar con mando.** El mouse y la pantalla táctil siguen apuntando a la ventana chica.
- Escala la imagen terminada, también la interfaz. FSR 4 dentro del juego se ve mejor cuando está disponible.
- Suma algo de latencia. No genera cuadros.
- Sin HDR.
- No toca el juego, pero ningún anti-cheat garantiza que acepte programas superpuestos.

## Costo y calidad

Milisegundos de GPU por cuadro, de 1280x720 a 1920x1080 (`Medir-escalador.cmd` mide el equipo propio):

| Modo | Radeon Vega 7 (Ryzen 5 5600H) | RTX 3060 Laptop | PSNR x1,5 |
|---|---|---|---|
| Bilineal | 0,35 | 0,05 | 37,2 dB |
| IA rápida | 4,63 | 0,62 | 41,2 dB |
| IA calidad | 11,54 | 2,35 | 41,7 dB |

Bicúbico da 39,0 dB. Falta medir en la Radeon 780M. El PSNR sale de 20 cuadros de película que la red no vio, no de juegos.

## Entrenar

Los pesos de `modelos/` salen de `entrenamiento/entrenar.py`, con 139 cuadros de [Sintel](https://durian.blender.org), [Big Buck Bunny](https://peach.blender.org) y [Elephants Dream](https://orange.blender.org) (© Blender Foundation, CC BY), bajados de [media.xiph.org](https://media.xiph.org).

## Compilar

`cargo build --release`. Las pruebas corren con `cargo test`; `cargo test -- --include-ignored` agrega una captura real, que necesita escritorio.
