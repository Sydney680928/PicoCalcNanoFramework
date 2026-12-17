# PicoCalcNano.Psram

Driver for the 8 MB PSRAM soldered on the PicoCalc mainboard, in pure C# on .NET nanoFramework. It comes with a small arena allocator.

## Supported hardware

| Module in the PicoCalc | Supported |
|---|---|
| Waveshare ESP32-S3-Pico | Yes |
| Raspberry Pi Pico / Pico W / Pico 2 / Pico 2 W | No |

The PSRAM is wired to ordinary GPIOs of the Pico socket. The ESP32-S3 can route its hardware SPI to any pin, so a plain `SpiDevice` is enough. On the RP2040 and RP2350 these pins do not match the hardware SPI functions (reaching the chip there needs PIO).

The PSRAM is **external storage**: it is not added to the managed heap. You read and write bytes at an address. Its content is lost when the power goes off.

## Wiring

Nothing to wire. With the ESP32-S3-Pico in the socket, the signals arrive here:

| PSRAM signal | Pico socket | ESP32-S3 GPIO |
|---|---|---|
| CS | GP20 | 4 |
| SCK | GP21 | 5 |
| SIO0 (MOSI) | GP2 | 13 |
| SIO1 (MISO) | GP3 | 14 |

## Quick start

```csharp
using nanoFramework.Hardware.Esp32;
using PicoCalcNano;

var psram = new PicoCalcPsram(UsePsramPins, UseSdPins);

if (!psram.Init())
{
    Debug.WriteLine(psram.ErrorMessage);
    return;
}

var data = new byte[256];
var back = new byte[256];

using (psram.Open())
{
    psram.Write(0x1000, data, 0, data.Length);
    psram.Read(0x1000, back, 0, back.Length);
}

static void UsePsramPins()
{
    Configuration.SetPinFunction(5, DeviceFunction.SPI2_CLOCK);
    Configuration.SetPinFunction(13, DeviceFunction.SPI2_MOSI);
    Configuration.SetPinFunction(14, DeviceFunction.SPI2_MISO);
}

static void UseSdPins()
{
    Configuration.SetPinFunction(1, DeviceFunction.SPI2_CLOCK);
    Configuration.SetPinFunction(2, DeviceFunction.SPI2_MOSI);
    Configuration.SetPinFunction(42, DeviceFunction.SPI2_MISO);
}
```

As with the other PicoCalcNano drivers on ESP32, the application assigns the pins: the package has no dependency on `nanoFramework.Hardware.Esp32`.

## Sharing the bus with the SD card

On the PicoCalc the display uses SPI1 and the SD card uses SPI2. The PSRAM shares SPI2 with the SD card, by routing the bus to different pins.

- `Open()` calls your first callback, then takes the bus.
- Disposing the object returned by `Open()` releases the bus, then calls your second callback. Use a `using` block: the bus is given back even if an exception is thrown.
- Do not use the SD card inside a `using (psram.Open())` block, and dispose your `PicoCalcSdCard` before opening the PSRAM.
- To copy a file from the SD card to the PSRAM, read a piece into RAM, then open the PSRAM and write it.

If nothing else uses the bus, use `new PicoCalcPsram()` and assign the pins once.

## Safe and Fast modes

The chip refreshes itself while its chip select is high. Its datasheet limits how long the chip select may stay low in one go (**tCEM, 8 µs**). Every call to `SpiDevice` costs about 0.5 ms in the CLR, so short packets are slow.

| Mode | Packet size | Measured read speed | Full screen image (200 KB) | tCEM |
|---|---|---|---|---|
| `Safe` (default) | 35 bytes (8 µs of clock) | 62 KB/s | about 3.2 s | Clock time within the limit, chip select low a bit longer (see below) |
| `Fast` | 1024 bytes | 1272 KB/s | about 0.16 s | **Exceeded about 25 times** |

```csharp
psram.Mode = PicoCalcPsramMode.Fast;
```

> **Note:** `Safe` is the most conservative mode, but it does not guarantee tCEM. On the ESP32 the chip select is a GPIO driven by software: it goes low before the SPI transfer is started and high after it has ended, so it stays low for the 8 µs of clock **plus the driver overhead** (not measured yet).

> **Warning:** `Fast` is outside of the chip's specification. On the test unit, 8 MB stayed intact after 10 minutes of continuous reads in this mode, but that is one chip, at room temperature. Another unit, or a warmer day, may corrupt data. Use `Fast` for data you can reload (pictures, sprites, caches) and `Safe` for anything else.

The SPI clock is 40 MHz. 80 MHz was tried and returns wrong data.

## Arena allocator

`PsramArena` hands out blocks of PSRAM one after the other, and frees them in groups.

```csharp
var arena = new PsramArena(psram);          // or new PsramArena(psram, start, size)

PsramBlock sprites = arena.Alloc(32 * 1024); // no bus access needed to allocate

PsramMark mark = arena.Mark();
PsramBlock level = arena.Alloc(200 * 1024);

using (psram.Open())                         // reading and writing need the bus
{
    level.Write(0, buffer);
    level.Read(0, buffer);
}

arena.Release(mark);                         // frees level, keeps sprites
arena.Reset();                               // frees everything
```

- A block checks its bounds, and throws if it is used after `Release` or `Reset`.
- The content of a new block is undefined (it is not cleared).
- Each live block is a small object on the managed heap: for many small items, allocate one block and index into it.

## API

### `PicoCalcPsram`

| Member | Description |
|---|---|
| `static int SpiBusId` | SPI bus id, default 2 |
| `static int PinCs` | Chip select GPIO, default 4 |
| `bool Init()` | Resets the chip and checks its ID. Call once, before `Open()` |
| `IDisposable Open()` | Takes the bus until the returned object is disposed. Cannot be nested |
| `bool IsOpen` | True while the bus is held |
| `PicoCalcPsramMode Mode` | `Safe` (default) or `Fast` |
| `int Size` | 8388608 |
| `string ErrorMessage` | Reason of the last `Init()` failure |
| `void Read(int address, byte[] buffer, int offset, int count)` | Reads from the PSRAM. Needs the bus |
| `void Write(int address, byte[] buffer, int offset, int count)` | Writes to the PSRAM. Needs the bus |

Transfers of any size are split internally. The class is not thread safe.

## Sample

`samples/PicoCalcPsramPhotos` is a photo slideshow: it loads pictures from the SD card into the PSRAM, then displays them from there (about 280 ms per full screen picture).

1. Convert your JPEG/PNG files: `python convertir.py source_folder output_folder` (needs `pillow` and `numpy`).
2. Copy the `.RAW` files (up to 40) to a `Photos` folder at the root of the SD card.
3. Open `samples/PicoCalcPsramPhotos/PicoCalcPsramPhotos.sln`, restore the NuGet packages and deploy.

Left / Right: previous / next picture. Enter: auto play.

