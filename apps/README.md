# Applications

Applications for the Clockwork **PicoCalc** written in C# with [.NET nanoFramework](https://nanoframework.net/) and the
[`PicoCalcNano` drivers](../README.md). Each application has its own folder with its source code and its documentation.
The compiled `.bin` files are published in the [Releases](../../../releases) of this repository, so you do not have to
build anything to try them.

## Applications

| Application | What it does | Boards | Documentation |
|---|---|---|---|
| NanoDock | Launcher: lists the `.bin` applications stored on the SD card and runs the one you choose, without flashing the board again | ESP32-S3-Pico, Pico W / Pico 2 W | [NanoDock/README.md](NanoDock/README.md) |

## How the `.bin` files work

A nanoFramework application is deployed as a `.bin` file: the application and the libraries it needs, packed together.
You can flash it to the board with `nanoff` (or from Visual Studio) instead of compiling it yourself.

Which `.bin` to take depends on your board:

| Board in the PicoCalc | Firmware | Files |
|---|---|---|
| Waveshare ESP32-S3-Pico | `ESP32_S3_QUAD` | `*Esp32.bin` |
| Raspberry Pi Pico W or Pico 2 W | `PICO_RP2040_W` or `PICO2_RP2350_W` | `*PicoW.bin` |

The firmware must be installed first, see [Firmware](../README.md#firmware) and
[docs/esp32-s3.md](../docs/esp32-s3.md). A `.bin` is built for the version of the libraries it was compiled with: the
library versions must be the ones of the firmware and of the launcher, which is why each release lists them.

### Flash an application on an ESP32-S3-Pico

Install the tool once (`dotnet tool install -g nanoff`), then, with the board connected by its USB port:

```
nanoff --target ESP32_S3_QUAD --serialport COM5 --deploy --image NanoDockEsp32.bin
```

Replace `COM5` with the port of your board (`nanoff --listports` lists them). `nanoff` finds the deployment area by
itself. Flashing an application replaces the one that was there.

## Applications that run from the SD card

A launcher like [NanoDock](NanoDock/README.md) is flashed once. The other applications are then simply `.bin` files
copied to a folder of the SD card, and you choose one in the menu. Such an application can only use the libraries that
the launcher contains, see the documentation of the launcher.
