# NanoDock

<img src="../../images/NanoDock.webp" title="" alt="NanoDock" width="600" data-align="center">

An application launcher for the Clockwork **PicoCalc**, for [.NET nanoFramework](https://nanoframework.net/). Put
nanoFramework applications (`.bin` files) in a folder of the SD card, pick one in the menu and it runs. You flash NanoDock
once; after that, adding or changing an application is a file copy, with no recompiling and no flashing.

## What is in the folder

Open `NanoDock.sln` in Visual Studio (with the nanoFramework extension).

| Project | Board in the PicoCalc | Firmware |
|---|---|---|
| `NanoDockEsp32` | Waveshare ESP32-S3-Pico | `ESP32_S3_QUAD` |
| `NanoDockPicoW` | Raspberry Pi Pico W or Pico 2 W | `PICO_RP2040_W` or `PICO2_RP2350_W` |

The two projects share the same code. The ESP32 one calls `Pico32Board.Configure()` at the start of `Main` to route the
pins ([docs/esp32-s3.md](../../docs/esp32-s3.md)). They differ by the libraries they contain, see
[Which applications can run](#which-applications-can-run).

Drivers used: `PicoCalcNano.Display` 0.6.0, `Keyboard` 0.2.0 and `SdCard` 0.5.0 (long file names and reading by pieces),
with `Console` 0.6.0, `Editor` 0.2.0 and `Sound` 0.4.0 so that applications can use them.

## Install

1. Install the nanoFramework firmware for your board, see [Firmware](../../README.md#firmware).
2. Flash NanoDock:
   - **ESP32-S3-Pico**: take `NanoDockEsp32.bin` from the [Releases](../../../../releases) and run
     `nanoff --target ESP32_S3_QUAD --serialport COM5 --deploy --image NanoDockEsp32.bin`
     (see [apps/README.md](../README.md)).
   - **Pico W / Pico 2 W**: open the solution in Visual Studio, set `NanoDockPicoW` as the startup project and deploy.
3. Format the SD card as FAT16 or FAT32 (see [docs/sd.md](../../docs/sd.md)), create a folder named **`NanoDock`** at its
   root, and copy your applications' `.bin` files into it.
4. Insert the card in the PicoCalc and reset the board.

```
SD card
└── NanoDock
    ├── PicoCalcGamesEsp32.bin
    └── My other application.bin
```

## Use

The menu lists the `.bin` files found in the `NanoDock` folder, by name without the extension. Long names with spaces and
accents are fine. Other files, and sub-folders, are ignored. The battery level is shown at the top right and refreshed
every 5 seconds.

| Key | Action |
|---|---|
| **Up** / **Down** | Move in the list (it scrolls) |
| **Enter** | Run the selected application |

While the application loads, a bar shows the progress. NanoDock then gives the screen, keyboard and SD card back and
starts the application.

When the application ends, NanoDock shows `Please wait...` and reboots the board, which brings the menu back. If an
application cannot be loaded, the screen shows why, in red; press **Esc** or **Enter** and the board reboots.

If the card cannot be read, or if the `NanoDock` folder is missing or has no `.bin` file, NanoDock says so on the screen
(`NanoDock folder not found !`, `NanoDock folder is empty !`, `Unable to initialize SDCard !`,
`Unable to mount SDCard !`). Fix the card and reset the board.

## Which applications can run

NanoDock loads the `.bin` as it is: the application and its own libraries. A library that is **already in NanoDock** is
not loaded again, the launcher's copy is used. Two rules follow:

- **Same versions.** If the application needs another version of a library than NanoDock contains, loading is refused
  with `Version mismatch: ... needs x, launcher has y`. Build the application with the library versions listed above.
- **Native libraries.** A library that has a native part must be in NanoDock, because it is linked to the firmware.
  Otherwise you get `Missing in launcher (native): ...`. Libraries that are only C# code (a game, a helper library) can
  simply be in the application's own `.bin`.

Libraries contained in each project:

| Library | `NanoDockEsp32` | `NanoDockPicoW` |
|---|---|---|
| `PicoCalcNano.Display`, `Keyboard`, `SdCard`, `Sound`, `Console`, `Editor` | yes | yes |
| `System.Device.Adc`, `Gpio`, `I2c`, `Pwm`, `Spi` | yes | yes |
| `System.Device.Wifi`, `System.Net`, `System.IO.Ports` | yes | yes |
| `System.IO.FileSystem`, `System.IO.Streams`, `System.Math`, `System.Threading`, `System.Text`, `System.Collections` | yes | yes |
| `nanoFramework.Hardware.Esp32`, `nanoFramework.Device.Bluetooth` | yes | no |

The application must be a program with a `Main` method. NanoDock finds it by itself: it is the assembly of the `.bin`
that has an entry point and that no other assembly references. The `.bin` is the one produced by Visual Studio in the
`bin\Debug` or `bin\Release` folder of the application's project, for example `PicoCalcGamesEsp32.bin`.

## Build it yourself

1. Open `NanoDock.sln` and restore the NuGet packages.
2. Choose `NanoDockEsp32` or `NanoDockPicoW` as the startup project, according to your board.
3. Deploy (F5), or take the `.bin` of the project's output folder and flash it as above.

## How it works

- `BinScanner` reads only the headers and a few tables of each assembly in the `.bin`, piece by piece, to find their
  names, versions, dependencies and the program's entry point. The whole file is never held in memory.
- `FatBinSource` reads the `.bin` from the card with the block reading of `PicoCalcFat` (`OpenRead`, `Seek`, `Read`).
- `BinLoader` checks everything before loading anything (a failed load cannot be undone without a reboot), then loads the
  assemblies one at a time, dependencies first, and calls `Main`.
