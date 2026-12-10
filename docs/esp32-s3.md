# Using the drivers with an ESP32-S3 (Waveshare ESP32-S3-Pico)

The PicoCalc takes any board with the Raspberry Pi Pico pinout. The Waveshare **ESP32-S3-Pico** has the same footprint,
so it can replace the Pico in the socket. The drivers work on it with the same code, with three differences you must
handle in your program:

1. **Route the pins.** On ESP32, an SPI bus, an I2C bus or a PWM output has to be attached to GPIO numbers with
   `Configuration.SetPinFunction` before it is used. The RP2040/RP2350 firmware does this itself. If you forget it,
   the display stays black, the keyboard is not found or the speakers stay silent.
2. **Use the ESP32 GPIO numbers.** The GPIO that sits at the position of "GP10" on the Pico is not GPIO 10 on the
   ESP32-S3-Pico. The drivers have static fields for the pins (defaults: the Pico numbers) that you set at startup.
3. **Bus ids are 1-based** on ESP32 (SPI1 = 1, SPI2 = 2), like on the Pico.

Tested with: Waveshare ESP32-S3-Pico (ESP32-S3R2, 16 MB flash, 2 MB PSRAM), firmware `ESP32_S3_QUAD`, CLR 1.18.0.93.
The Pico and Pico 2 behaviour is unchanged: with their defaults the drivers work as before.

Wi-Fi and BLE also work on this board and firmware (about 770 KB of managed memory are free once the firmware is
running, see the memory figures below).

> The program needs the NuGet package `nanoFramework.Hardware.Esp32` (for `Configuration.SetPinFunction`). The PicoCalc
> drivers do not depend on it, so the Pico projects do not carry it.

## Pin correspondence

Measured on the underside of the boards (silkscreen). Power, GND and RUN/EN are at the same positions.

| Function | Pico | ESP32-S3-Pico | ESP32 function to route |
|---|---|---|---|
| Display SCK | GP10 | 35 | `SPI1_CLOCK` |
| Display MOSI | GP11 | 36 | `SPI1_MOSI` |
| Display MISO | GP12 | 37 | `SPI1_MISO` (required by the firmware, see below) |
| Display CS | GP13 | 38 | plain GPIO, driven by the driver |
| Display DC | GP14 | 39 | plain GPIO |
| Display RST | GP15 | 40 | plain GPIO |
| Keyboard SDA | GP6 | 17 | `I2C1_DATA` |
| Keyboard SCL | GP7 | 18 | `I2C1_CLOCK` |
| SD MISO | GP16 | 42 | `SPI2_MISO` |
| SD CS | GP17 | 41 | plain GPIO (managed driver) or chip select of the native `SDCard` |
| SD SCK | GP18 | 1 | `SPI2_CLOCK` |
| SD MOSI | GP19 | 2 | `SPI2_MOSI` |
| Sound, left speaker | GP26 | 7 | `PWM1` |
| Sound, right speaker | GP27 | 8 | `PWM3` |
| Serial UART TX / RX | GP0 / GP1 | 11 / 12 | `COM1_TX` / `COM1_RX` |

On the ESP32-S3-Pico, the pin at the position of the Pico's ADC_VREF is GPIO 10: do not use it as an output.

## Board configuration: copy this file

Call `Pico32Board.Configure()` first thing in `Main`, before creating any driver.

```csharp
using nanoFramework.Hardware.Esp32;
using PicoCalcNano;

internal static class Pico32Board
{
    // Display (SPI1)
    private const int DisplaySck = 35, DisplayMosi = 36, DisplayMiso = 37;
    private const int DisplayCs = 38, DisplayDc = 39, DisplayRst = 40;

    // Keyboard (I2C1)
    private const int KeyboardSda = 17, KeyboardScl = 18;

    // SD card (SPI2)
    private const int SdMiso = 42, SdCs = 41, SdSck = 1, SdMosi = 2;

    // Serial port COM1 (USB-C of the PicoCalc, UART1 of the ESP32)
    private const int SerialTx = 11, SerialRx = 12;

    // Speakers
    private const int SoundLeft = 7, SoundRight = 8;

    public const int DisplaySpiBus = 1;
    public const int SdSpiBus = 2;
    public const int KeyboardI2cBus = 1;
    public const int KeyboardAddress = 0x1F;

    public static void Configure()
    {
        // The firmware wants MISO too, even if the display driver only writes.
        Configuration.SetPinFunction(DisplaySck, DeviceFunction.SPI1_CLOCK);
        Configuration.SetPinFunction(DisplayMosi, DeviceFunction.SPI1_MOSI);
        Configuration.SetPinFunction(DisplayMiso, DeviceFunction.SPI1_MISO);

        Configuration.SetPinFunction(KeyboardSda, DeviceFunction.I2C1_DATA);
        Configuration.SetPinFunction(KeyboardScl, DeviceFunction.I2C1_CLOCK);

        Configuration.SetPinFunction(SdSck, DeviceFunction.SPI2_CLOCK);
        Configuration.SetPinFunction(SdMosi, DeviceFunction.SPI2_MOSI);
        Configuration.SetPinFunction(SdMiso, DeviceFunction.SPI2_MISO);

        Configuration.SetPinFunction(SerialTx, DeviceFunction.COM1_TX);
        Configuration.SetPinFunction(SerialRx, DeviceFunction.COM1_RX);

        // PWM1 and PWM3 belong to two different LEDC timers, so the two speakers can play different notes at once.
        Configuration.SetPinFunction(SoundLeft, DeviceFunction.PWM1);
        Configuration.SetPinFunction(SoundRight, DeviceFunction.PWM3);

        PicoCalcDisplay.SpiBusId = DisplaySpiBus;
        PicoCalcDisplay.PinSck = DisplaySck;
        PicoCalcDisplay.PinMosi = DisplayMosi;
        PicoCalcDisplay.PinCs = DisplayCs;
        PicoCalcDisplay.PinDc = DisplayDc;
        PicoCalcDisplay.PinRst = DisplayRst;

        PicoCalcSdCard.SpiBusId = SdSpiBus;
        PicoCalcSdCard.PinCs = SdCs;

        PicoCalcSound.PinLeft = SoundLeft;
        PicoCalcSound.PinRight = SoundRight;
    }
}
```

Then, for example:

```csharp
Pico32Board.Configure();

var display = new PicoCalcDisplay();   // 40 MHz on ESP32 (62.5 MHz on a Pico), see Display below
display.Init();

var keyboard = new PicoCalcKeyboard(Pico32Board.KeyboardI2cBus, Pico32Board.KeyboardAddress);
keyboard.Start();
```

## Driver by driver

### Display

- Use `new PicoCalcDisplay()`: the SPI clock is chosen from the platform (`PicoCalcDisplay.DefaultClockFrequency`): 40 MHz
  on an ESP32, 62.5 MHz on a Pico. The 62.5 MHz of the Pico is not needed here; 40 MHz is what was tested. You can still
  pass a clock yourself, or set `DefaultClockFrequency` before creating the display.
- Measured at 40 MHz on the ESP32-S3-Pico: `FillScreen` about 80 ms, a full-screen canvas about 87 ms.
- Buffers larger than 16 KB are sent in several SPI transfers. This is automatic (`PicoCalcDisplay.MaxSpiTransfer`).
  It works around a firmware limitation, see [Pitfalls](display.md#pitfalls-found-on-the-way).
- The canvas is allocated in the managed heap: about 770 KB of managed memory were free on the test board, so
  canvases of 120 x 120 pixels or more are fine.

### Keyboard

- Pass the bus id and the address explicitly: `new PicoCalcKeyboard(1, 0x1F)`. The automatic detection
  (`new PicoCalcKeyboard()`) also works on ESP32 (the console uses it), once `Pico32Board.Configure()` has routed the
  I2C pins.
- The battery reading works.

### SD card: two ways

| | Native `SDCard` (`nanoFramework.System.IO.FileSystem`) | `PicoCalcSdCard` + `PicoCalcFat` (this repository) |
|---|---|---|
| Speed (64 GB SDXC, FAT32) | about 826 KB/s write, 552 KB/s read | about 50 KB/s write, 100 KB/s read |
| 64 GB SDXC card (FAT32) | works | works |
| 1 GB SD v1 card (FAT16 or FAT32) | **fails to mount** (`CLR_E_VOLUME_NOT_FOUND`) | works |
| API | `D:\` volume, `System.IO` classes | block read/write and `PicoCalcFat` methods |

- With the native driver, give the SPI bus and chip select: `new SDCard(new SDCardSpiParameters { slotIndex = 0,
  spiBus = 2, chipSelectPin = 41 })`, then `Mount()`. The firmware needs the `SPI2` pins routed as above.
- The one standard capacity card tested (1 GB, SD v1) did not mount with the native driver on the ESP32-S3, in FAT16 and
  in FAT32. It mounts and works with `PicoCalcSdCard`, at every SPI clock tried (100 kHz to 1 MHz for the
  initialisation, 10 to 26 MHz for the data). The cause is not known. A 64 GB SDXC card works with both.
- The speed of `PicoCalcSdCard` does not depend on the SPI clock (10 to 26 MHz gave the same speed): the limit is the
  managed code, which exchanges the bytes one by one.

- **Do not leave the SD card out of `Pico32Board.Configure()`.** If the `SPI2` pins are not routed and
  `PicoCalcSdCard.SpiBusId` is not set to 2, `PicoCalcSdCard.Init()` throws a `SpiDeviceAlreadyInUseException`
  (preceded by a `NotSupportedException` in `SpiDevice.NativeOpenDevice`): the SD driver then tries the bus 1, which the
  display already uses. This happens even if your program does not use the SD card yet, as soon as it calls `Init()`.

### Sound

- Set `PicoCalcSound.PinLeft` and `PinRight` and route the pins to `PWM1` and `PWM3` as above, **before the first sound**.
  Each `PwmN` belongs to one LEDC timer (PWM1 and PWM2 to timer 0, PWM3 and PWM4 to timer 1...). Using one timer for
  each speaker lets the two sides play different frequencies at the same time, which the Pico cannot do.
- `Thread.Sleep` on this firmware seems to round short waits up to about 10 ms: a note of 1 ms followed by the
  15 ms `NoteGap` takes about 30 ms. Sweeps and noises (steps of 5 ms) are a little slower than on the Pico,
  but their total duration is respected. Notes and melodies are not affected.

### Console

`PicoCalcConsole` creates its own display and keyboard. On ESP32, call `Pico32Board.Configure()` **first**, then create
`new PicoCalcConsole()` (it takes the 40 MHz clock of the display by itself). The keyboard detects its I2C bus by itself. Tested on the
ESP32-S3-Pico: the text screen, the keyboard input and the cursor work as on the Pico.

### Serial port

`Pico32Board.Configure()` routes `COM1` to GPIO 11 (TX) and 12 (RX), the UART wired to the USB-C port of the PicoCalc. After that,
`new SerialPort("COM1", 115200)` works as on the Pico, see [serial.md](serial.md). Tested on the ESP32-S3-Pico.

## Not tested

- Other ESP32 boards in the PicoCalc socket: pin numbers and routing are specific to the ESP32-S3-Pico.
