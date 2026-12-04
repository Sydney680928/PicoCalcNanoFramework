# PicoCalcNano samples

Sample applications for the Clockwork **PicoCalc**, written in C# with [.NET nanoFramework](https://nanoframework.net/),
for a Raspberry Pi **Pico or Pico 2** and for a Waveshare **ESP32-S3-Pico** in the socket. They use the
[`PicoCalcNano` drivers](../../README.md) as NuGet packages, as your own program would.

Use them to:

- see what each driver can do;
- check that your PicoCalc, your board and your firmware work;
- find example code to start your own program.

## What is in the solution

Open `PicoCalcNanoSample.sln` in Visual Studio (with the nanoFramework extension).

| Pico / Pico 2 | ESP32-S3-Pico | Content |
|---|---|---|
| `PicoCalcNanoSample` | `PicoCalcNanoSampleEsp32` | A menu that starts one demo per feature |
| `PicoCalcMatrix` | `PicoCalcMatrixEsp32` | A "digital rain" animation, and an example of fast drawing |

The ESP32 projects run the same demos. They call `Pico32Board.Configure()` at the start of `Main`, which routes the pins
of the board and gives the pin numbers to the drivers (`Pico32Board.cs` in each project). See
[docs/esp32-s3.md](../../docs/esp32-s3.md).

## Build and run

1. Flash nanoFramework on your board. On a Pico or Pico 2, use CLR 1.18.0.96 or later (needed for the sound). On the
   ESP32-S3-Pico, use the `ESP32_S3_QUAD` firmware. See [Firmware](../../README.md#firmware).
2. Open the solution and restore the NuGet packages.
3. Set the project that matches your board as the startup project.
4. Deploy.

## The demo menu

<img src="../../images/demo_app.png" alt="The PicoCalcNano demo menu on a PicoCalc" width="400">

Press a function key to start a demo. F6, F7 and F8 are Shift + F1, Shift + F2 and Shift + F3.

| Key | Demo | What it shows | Leave with |
|---|---|---|---|
| F1 | Keyboard | Code, character and modifiers of every key press | Shift + Esc |
| F2 | Display | Colors and text sizes, an in-memory canvas, the text screen with scrolling | Esc, or go through the pages |
| F3 | Sound | Beep, scale, melody, sound effects, choice of the speaker | Esc |
| F4 | Console | A small command interpreter: `help`, `clear`, `echo`, `calc`, `graph` | `bye` |
| F5 | SD card | Card and file system information, root folder, a file written, read back and deleted | Any key at the end |
| F6 | Serial | Echo between the PicoCalc and a PC over USB-C | Esc |
| F7 | Symbols | User-defined characters, redefined while on screen | Esc |
| F8 | Editor | Full-screen text editor: F1 saves to the SD card, F2 loads a file | Esc |

- **SD card** (F5, F8): the card must be formatted in FAT16 or FAT32. File names are in 8.3 format.
- **Serial** (F6): open the COM port of the PicoCalc on the PC in a terminal, 115200 baud, 8N1, no flow control. See
  [docs/serial.md](../../docs/serial.md). The serial port is documented and tested on the Pico only.

## Digital rain (`PicoCalcMatrix`, `PicoCalcMatrixEsp32`)

Columns of characters fall down the screen. **+** and **-** change the number of columns; any other key stops the
animation and shows timing measures, then a second key ends the program.

<img src="../../images/matrix.gif" alt="The PicoCalcNano demo menu on a PicoCalc" width="400">

It shows how to draw fast: the characters are converted into pixels once, then each column is rebuilt in memory and sent
to the display in a single transfer with `PicoCalcDisplay.WriteRaw`.

## Reading the code

| File | Content |
|---|---|
| `Program.cs` | The menu |
| `Demo*.cs` | One file per demo |
| `Ui.cs` | Display, text screen and keyboard opened and released together |
| `Pico32Board.cs` | Pins of the ESP32-S3-Pico (ESP32 projects only) |

A pin or a bus can only be opened once. Each demo therefore opens what it needs and releases it with `Dispose` before
returning to the menu. The console and editor demos use `PicoCalcConsole`, which owns its display and keyboard.

## Documentation of the drivers

[Keyboard](../../docs/keyboard.md), [Display](../../docs/display.md), [Console](../../docs/console.md),
[Editor](../../docs/editor.md), [SD card](../../docs/sd.md), [Sound](../../docs/sound.md).

## License

Apache License 2.0, like the rest of the repository: see [LICENSE](../../LICENSE).
