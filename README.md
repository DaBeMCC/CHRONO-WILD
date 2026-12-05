# CHRONO WILD

**Tu máquina del tiempo se estrelló en una isla del Jurásico. Tienes quince días para encontrar sus seis piezas antes de que el meteorito que ves en el cielo borre la isla… y los raptores ya olieron el metal.**

Juego de supervivencia en primera persona hecho en Unity 6 (URP) para Windows, Linux y navegador.

**▶ Juégalo en el navegador: [belial11.itch.io/chrono-wild](https://belial11.itch.io/chrono-wild?secret=F8SuTSRLVSze1gNv0KMHWM6McOs)**

![La máquina del tiempo cae sobre la isla](Media/01_caida_de_la_maquina.jpg)

| | |
|---|---|
| ![Naufragio en la playa](Media/02_naufragio_en_la_playa.jpg) | ![Jungla jurásica](Media/03_jungla_jurasica.jpg) |
| ![Noche junto al fogón](Media/04_noche_junto_al_fogon.jpg) | |

## Cómo ejecutarlo

No hace falta tener Unity. La forma más rápida es jugarlo en el navegador desde [itch.io](https://belial11.itch.io/chrono-wild?secret=F8SuTSRLVSze1gNv0KMHWM6McOs). Para las versiones de escritorio, descarga el paquete (`Presentation_Package.zip`) y descomprímelo.

| Plataforma | Cómo abrirlo |
|---|---|
| **Windows 10/11 (64 bits)** | Doble clic en `Build_Final/Windows/CHRONO_WILD.exe` (deja la carpeta `CHRONO_WILD_Data` al lado). |
| **Linux (64 bits)** | `cd Build_Final/Linux && chmod +x CHRONO_WILD.x86_64 && ./CHRONO_WILD.x86_64` |
| **Navegador** | `cd Build_Final/WebGL && python3 -m http.server 8000` y abre <http://localhost:8000> en Chrome o Edge. |

Requisitos de escritorio: GPU con DirectX 11/12 o Vulkan, 8 GB de RAM y 1 GB de disco. El juego arranca en ventana de 1600×900. La calidad gráfica y los 60/120 Hz se cambian en Ajustes.

### Controles

| Acción | Tecla |
|---|---|
| Moverse / correr / saltar | `W A S D` / `Shift` / `Espacio` |
| Recoger, usar, construir | `E` |
| Golpear y talar · tensar el arco | Clic izquierdo |
| Lanzar la lanza | Clic derecho |
| Herramientas (hacha, lanza, garrote, antorcha, arco) | `1` a `5` |
| Mochila · planos de construcción | `P` · `B` |
| Escáner de piezas · dormir junto al fogón | `Q` · `Z` |
| Ocultar la guía · pausa | `J` · `Esc` |

## Qué hay en el juego

- **Guía por objetivos**: indica qué hacer, hacia dónde ir (*«al noreste, a tu izquierda, 120 m»*) con una flecha en pantalla, y explica por qué cada paso importa.
- **Supervivencia**: hambre, sed, energía y resistencia; hay que hervir el agua sucia y asar la carne, que se pudre con el tiempo.
- **Construcción**: fogón, refugio, recolector de lluvia, paredes de troncos, leñera y cabaña. Todos los árboles grandes del bosque se pueden talar.
- **Armas**: hacha, lanza arrojadiza, garrote, antorcha y arco con flechas recuperables.
- **Fauna con IA**: raptores que patrullan, flanquean en manada y temen al fuego; dryosaurios que huyen; un T-Rex que no le teme a nada; fichas de campo con datos paleontológicos reales.
- **Historia**: cinemática de llegada, diario de la expedición en cada pieza recuperada y dos finales (reparar la máquina o el impacto del meteorito con su tsunami).
- **Mundo vivo**: isla procedural con playa, jungla, pantano, páramo y volcán; ciclo día/noche, clima dinámico y océano con olas que rompen según la profundidad.

## Stack técnico

- **Motor**: Unity 6 (6000.6.3f1) con Universal Render Pipeline 17.6.
- **Paquetes**: Input System 1.20, Cinemachine 6.6, Timeline, uGUI.
- **Shaders propios (HLSL)**: océano costero con rompiente según el fondo marino, borde de rompiente, charcos, terreno con *parallax occlusion mapping* en varias pasadas, cielo y niebla volumétricos (*renderer feature* de URP).
- **Arquitectura**: el sistema de supervivencia está dividido en clases parciales por tema (comida, herramientas, construcción, carga, guardado, armas a distancia, descanso) y los sistemas se comunican por eventos. El guardado es JSON con escritura atómica (archivo temporal + reemplazo).
- **IA**: máquina de estados (patrulla, descanso, alerta, persecución, mordisco y recuperación) con navegación por *steering*, flanqueo en manada y una capa de animación procedural (inercia, inclinación en curvas, seguimiento de cabeza).
- **Calidad**: bot de pruebas que juega solo pulsando teclas y genera informes (errores, tirones de FPS, atascos); optimización guiada por el Profiler (cascadas de sombra 4→2, sin asignaciones de memoria por frame, LOD e impostores).
- **Builds**: Windows (Mono), Linux y WebGL, generadas desde el menú *CHRONO WILD → Build final*.

## Créditos

**Equipo**

- **David Luis Machaca Machaca**: isla procedural y biomas, arte del entorno y vegetación con LOD, iluminación, shaders propios, clima y día/noche, historia y cinemática, mecánicas de supervivencia y construcción, armas, T-Rex, escenarios del meteorito, optimización y builds.
- **Gerardo Adolfo Canales Ramirez**: prototipo de IA del velociraptor, mochila e inventario, objetos recogibles, menú, vida, pantalla de *game over* y manos en primera persona.

La música y las voces del diario de la expedición son originales del equipo.

**Recursos de terceros que piden atribución**

| Recurso | Autor | Licencia |
|---|---|---|
| RPG Sound Pack (efectos de sonido) | Kenney · [kenney.nl](https://www.kenney.nl) | CC0 1.0 (el autor pide que se le acredite) |
| Noto Sans | Google Fonts | SIL Open Font License 1.1 (licencia incluida junto a la fuente) |

Los demás recursos externos tienen licencias que no exigen atribución.

## Estado del proyecto

**Terminado (versión 1.0, Gold Master)**: el ciclo completo de juego de principio a fin (menú, partida, dos finales, guardado al dormir), las builds de Windows, Linux y navegador, y el video de respaldo.

**Quedó fuera**:

- Las otras cinco especies del pack de Quaternius (triceratops, estegosaurio, parasaurolophus, apatosaurio y velociraptor low-poly) están importadas, pero aún no tienen comportamiento.
- La versión web va sin ondas de agua simuladas ni iluminación por sondas, porque WebGL no soporta *compute shaders*.
- No hay modo cooperativo ni versión para consola: son los siguientes pasos.

---
Universidad Continental · Desarrollo de Videojuegos · 2026
