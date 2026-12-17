# Changelog

All notable changes to this repository are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The packages are versioned
independently, and the entries say which package they concern. A release of several packages is tagged with the highest
package version (`v0.6.0`); a release of a single package is tagged with the package name and its version
(`sdcard-v0.5.0`).

## [Unreleased]

## [Psram 0.1.0] - 2026-12-17

### Added

- `PicoCalcNano.Psram` (new package): access to the 8 MB PSRAM of the PicoCalc with a Waveshare ESP32-S3-Pico in the
  socket, in pure C#. `PicoCalcPsram` reads and writes bytes at an address; `PsramArena` and `PsramBlock` allocate and
  release blocks in it. The SPI bus is only held inside `using (psram.Open())`, so it can be shared with the SD card
  through two pin-routing callbacks. Two modes: `Safe` (default, short packets of 8 us of clock to stay close to the
  chip's tCEM, not guaranteed) and `Fast` (1 KB packets, much faster, far outside of the chip's specification). Guide: [docs/psram.md](docs/psram.md).
- Sample `samples/PicoCalcPsramPhotos`: a photo slideshow, SD card to PSRAM to display.

## [SdCard 0.5.0] - 2026-12-16

### Added

- `PicoCalcNano.SdCard`: long file names. Files and folders can be listed, read, created, renamed and deleted with
  their long name (`PicoCalcFatEntry.LongName`); `Name` stays the short 8.3 alias. Folders now grow when they are full
  (except the FAT16 root). Guide: [docs/sd.md](docs/sd.md).

- `PicoCalcNano.SdCard`: `PicoCalcFat.OpenRead(path)`, `Seek(position)`, `Read(buffer, count)`,
  `Read(buffer, offset, count)`, `CloseRead()`, `IsReadOpen`, `ReadLength` and `ReadPosition` read a file piece by piece,
  from any position, for files that do not fit in memory. Only a 512-byte sector is held. Guide: [docs/sd.md](docs/sd.md).

### Changed

- `PicoCalcNano.SdCard`: a new name written in lower or mixed case now keeps its case (it was stored in upper case).
  `Name` is unchanged for 8.3 names, `LongName` shows the case.

### Fixed

- `PicoCalcNano.SdCard`: replacing a file with `WriteFile` when the card did not have enough free space lost the old
  content and left the file system inconsistent. The new content is now written before the old one is freed.

## [0.6.0] - 2026-12-06

### Added

- `PicoCalcNano.SdCard`: `PicoCalcFat.BeginFile(path)`, `AppendFile(data, count)`, `EndFile()`, `AbortFile()` and `IsFileOpen` write a
  file piece by piece, for files that do not fit in memory. Only a 512-byte sector is held at a time; a replaced file stays
  intact until `EndFile`, and a failed `AppendFile` frees the clusters it took. Tested on FAT16 and FAT32 images (clusters
  of 512 bytes to 4 KB, replaced files, aborted writes, empty files) with `fsck.fat` clean. Guide: [docs/sd.md](docs/sd.md).
- Screenshots as BMP files. The panel cannot be read back, so they are rebuilt from the text screen and from the
  canvas. `PicoCalcTextScreen.ToBmp(withCursor)` and `WriteBmp(sink, withCursor)` give a 320 x 320 BMP with 4 bits per
  pixel and the 16 colors of the palette (51318 bytes, exact colors). `PicoCalcConsole.ScreenshotBmp(cursor)` and
  `WriteScreenshot(sink, cursor)` do the same under the console lock. `PicoCalcCanvas.ToBmp()` and `WriteBmp(sink)` give a
  24-bit BMP. `PicoCalcBmpSink` receives a file piece by piece, for files that do not fit in memory. The result of
  `ToBmp` / `ScreenshotBmp` can be written with `PicoCalcFat.WriteFile`. New file `PicoCalcBmp.cs` in
  `PicoCalcNano.Display`.

## [0.5.0] - 2026-12-03

Packages in this release: `PicoCalcNano.Display` 0.5.0, `PicoCalcNano.Console` 0.5.0, `PicoCalcNano.Editor` 0.1.0 (new)
and `PicoCalcNano.SdCard` 0.3.0 (NuGet tag `esp32` only, no code change). `PicoCalcNano.Keyboard` and
`PicoCalcNano.Sound` are unchanged and stay in 0.2.0 and 0.4.0.

### Added

- `PicoCalcNano.Editor` (new package): `PicoCalcEditor`, a full-screen text editor that a program can call, built on the
  console. `Edit(text)` returns the edited text. A callback can be attached to any key (`SetKey`, `SetCtrlKey`): it can
  load or save the text, insert text, ask a question in the status bar (`Prompt`, `Confirm`, `Message`) or close the
  editor, without leaving it. Long lines scroll horizontally. Guide: [docs/editor.md](docs/editor.md). It needs
  `PicoCalcNano.Console` and `PicoCalcNano.Keyboard`.
- `PicoCalcNano.Display`: `DefaultClockFrequency`, the SPI clock to use. It is found from the platform of the firmware:
  40 MHz on an ESP32 (`Esp32ClockFrequency`), 62.5 MHz on the RP2040 and RP2350 (`PicoClockFrequency`). It can be set
  before the display is created. `PicoCalcNano.Display` therefore depends on the `nanoFramework.Runtime.Native` package.

### Fixed

### Changed

- `PicoCalcNano.Display`, `PicoCalcNano.Console`: the constructors without a frequency (`new PicoCalcDisplay()`,
  `new PicoCalcConsole()`) use `DefaultClockFrequency`. `new PicoCalcDisplay()` used 10 MHz before, it now goes at the
  speed of the platform. `new PicoCalcConsole()` no longer needs 40 MHz to be given on an ESP32. A frequency passed to a
  constructor is still used as it is.
- `docs/esp32-s3.md`: the console is tested on the ESP32-S3 and the automatic detection of the keyboard bus works. The guide
  warns that `Configure()` must also route the SD card pins and set `PicoCalcSdCard.SpiBusId`, otherwise
  `PicoCalcSdCard.Init()` throws a `SpiDeviceAlreadyInUseException`.

## [0.4.0] - 2026-12-02

### Added

- ESP32-S3 support (tested on a Waveshare ESP32-S3-Pico with `ESP32_S3_QUAD`, CLR 1.18.0.93): new guide
  [docs/esp32-s3.md](docs/esp32-s3.md) with the pin correspondence, a ready-to-copy board configuration, and notes for each
  driver. The drivers need no new dependency.
- `PicoCalcNano.Display`: `PinSck`, `PinMosi`, `PinCs`, `PinDc` and `PinRst` static fields (defaults: the Pico pins) and
  `MaxSpiTransfer`.
- `PicoCalcNano.Sound`: `PinLeft` and `PinRight` are static fields (defaults 26 and 27).
- `PicoCalcNano.SdCard`: `PinCs` is a static field (default 17).

### Fixed

- `PicoCalcNano.Display`: buffers larger than 32767 bytes (a full-screen canvas, for instance) were corrupted on ESP32,
  because the native `SpiDevice` code keeps the start and length of a `SpanByte` in 16-bit integers. Large buffers are now
  sent in pieces of at most `MaxSpiTransfer` bytes (16384 by default). The Pico targets share that native code and are very
  probably concerned too (not tested).

### Changed

- `PicoCalcNano.Display`, `PicoCalcNano.Sound`, `PicoCalcNano.SdCard`: the pin numbers were constants, they are now
  static fields with the same values. Existing programs are not affected.
- `PicoCalcNano.SdCard`: documented on the ESP32-S3, where it mounts a 1 GB standard capacity card that the native `SDCard`
  of the firmware does not.

## [0.3.2] - 2026-11-28

### Fixed

- `PicoCalcNano.Console`: `CursorVisible = false` had no effect, because the cursor blink overwrote it every 500 ms.
  The setting is now kept separately and the cursor stays hidden. `CursorVisible` can also be set before `Start()`.

## [0.3.1] - 2026-11-26

### Added

- `PicoCalcNano.Console`: `Keyboard` property, the keyboard owned by the console (like `Display`). It gives access to the
  features that do not go through the console, for instance the battery: `console.Keyboard.ReadBattery(out percent,
  out charging)`. Do not call `Start()`, `Stop()` or `Dispose()` on it and do not subscribe to its `KeyDown` event, the
  console relies on them.

## [0.3.0] - 2026-11-25

### Added

- `PicoCalcNano.Keyboard`: battery level and charging state. `ReadBattery(out percent, out charging)`, `BatteryPercent`,
  `IsCharging` and `ReadBatteryRaw()` read the battery register of the keyboard MCU (level 0 to 100, charging flag).
  They can be called from any thread while the keyboard is started. Needs keyboard firmware 1.2 or later.
- `PicoCalcNano.Display`: user-defined symbols. `PicoCalcSymbols.Define()` gives a shape to the codes U+007F and
  U+0080 to U+009F (33 codes, blank in the font): hearts, gauges, sprites, box-drawing characters. The text screen
  redraws the cells that show a symbol when it is redefined.
- `PicoCalcNano.Display`: colors per character in `PicoCalcTextScreen`. Every cell has its own text and background
  colors, taken from a palette of 16 colors with the names and numbers of the .NET `ConsoleColor` enumeration
  (`PicoCalcPalette`) and the default colors of the Windows console. `Foreground` and `Background` can be changed at
  any time and apply to the text written afterwards. `GetPaletteColor()`, `SetPaletteColor()` and
  `NearestColorIndex()` give access to the RGB value of the palette entries.
- `PicoCalcNano.Console`: `Foreground` and `Background` can be changed at any time (the text already displayed keeps
  its colors), and `GetPaletteColor()`, `SetPaletteColor()`, `NearestColorIndex()` and `PaletteSize`. `Clear()` erases
  with the current background color. `PicoCalcNano.Console` therefore needs `PicoCalcNano.Display` 0.3 or later.
- `PicoCalcNano.Display`: `WindowCache` property. A column range or a row range of the drawing window that has not changed
  since the previous call is not sent to the controller again (two SPI transfers saved each time). `SetWindow()` also
  no longer allocates arrays.

### Fixed

- `PicoCalcNano.Keyboard`: the accents of the copyright header of `PicoCalcKeyboard.cs` were corrupted.
- `PicoCalcNano.Sound`: the effects (`Sweep`, `Noise`, `S:` / `SF:` / `N:` / `NF:` in a melody) measured their duration with
  `DateTime.UtcNow`, which does not advance on a firmware whose clock was never set (for instance right after flashing
  the CLR): the effect then never ended. They now use a `Stopwatch`, so `PicoCalcNano.Sound` depends on the
  `nanoFramework.System.Diagnostics.Stopwatch` package.

### Changed

- `PicoCalcNano.Display`: faster drawing. `HoldChipSelect` and `WindowCache` are now **on by default**; a character
  drawn alone goes from 12.5 to 6.0 ms on an RP2040 (3.6 ms on an RP2350), a strip of pixels from 11.7 to 5.4 ms.
  Set them to `false` to get the 0.2 behavior.
- `PicoCalcNano.Display`: `DrawGlyphs` paints the run with the background color and then copies only the glyph rows
  that have pixels (spaces and empty rows are skipped): a line of 39 characters goes from 64 to about 37 ms.
- **Breaking change** (`PicoCalcNano.Console`, `PicoCalcNano.Display`): `PicoCalcConsole.ForegroundColor` and
  `BackgroundColor` (`0xRRGGBB` fields, to set before `Start()`) are replaced by `Foreground` and `Background`, which
  are palette indexes (0 to 15, use `PicoCalcPalette`). Replace `console.ForegroundColor = PicoCalcColors.Red` by
  `console.Foreground = PicoCalcPalette.Red`, or use `NearestColorIndex(rgb)` for an RGB color. The same change applies
  to `PicoCalcTextScreen`. `PicoCalcDisplay` and `PicoCalcCanvas` still use `0xRRGGBB` colors.

## [0.2.0] - 2026-11-19

Packages in this release: `PicoCalcNano.Display` 0.2.0, `PicoCalcNano.Console` 0.2.0 and `PicoCalcNano.Sound` 0.2.0.
`PicoCalcNano.Keyboard` and `PicoCalcNano.SdCard` are unchanged and stay in 0.1.0.

### Added

- `PicoCalcNano.Sound`: sound effects. `Sweep(fromHz, toHz, ms [, fadeOut])` (glide between two frequencies) and
  `Noise(minHz, maxHz, ms [, fadeOut])` (pseudo-noise), with the `StepMs` property (step duration, default 5 ms).
  The effects follow the real elapsed time, so the requested duration is respected.
- `PicoCalcNano.Sound`: effects in the melody string, mixed with the notes: `S:2400>300:130` (sweep), `SF:` (sweep
  with fade-out), `N:100-3000:400` (noise) and `NF:` (noise with fade-out).
- `PicoCalcNano.Sound`: `PicoCalcEffect` (`Laser`, `Jump`, `Coin`, `Siren`, `Explosion`, `Wind`, `Fall`, `Tick`) with
  `PlayEffect()`, `PlayEffectAsync()` and `EffectMelody()`, which returns the melody string of an effect.
- Demo: sound effects (key 5) and a notes + effects jingle (key 6) in the sound demo.
- `PicoCalcNano.Console`: `Busy` property. When true, the cursor is a blinking hourglass instead of the block, to show
  that a program is running; when false, the usual block (waiting for input).
- `PicoCalcNano.Display`: `PicoCalcTextScreen.CursorGlyph`, a custom shape for the text cursor (16 bytes, 8x16). The
  console uses it for the hourglass. `PicoCalcNano.Console` therefore needs `PicoCalcNano.Display` 0.2 or later.
- `PicoCalcNano.Console`: `CancelRead()` and `ReadCancelled`. Another thread can now end a `ReadLine` that is waiting
  (for example when a program is started from a PC while the console waits for a command): `ReadLine` returns `null`,
  the typed text stays on the screen and the cursor goes to the next line, so that the output of the program does not
  collide with the input line.
- `docs/serial.md`: how to use the serial port of the PicoCalc USB-C connector (`COM1`, with the standard
  `nanoFramework.System.IO.Ports` package), and why `COM2` (the debugger channel) must not be used.
- Demo: new F6 entry, a serial echo between the PicoCalc and a terminal on the PC.

### Changed

- `PicoCalcNano.Sound`: `Tone` is now built on an internal method that does not touch `Volume` or `NoteGap`; its
  behaviour is unchanged.
- README: the native `SDCard` class of `nanoFramework.System.IO.FileSystem` is not implemented on the Pico targets,
  which is why the SD card driver is written in C#.

## [0.1.0] - 2026-11-17

First release. The five packages are published together on nuget.org in version 0.1.0.

### Added

- `PicoCalcNano.Keyboard`: keyboard driver (key events with code, character and modifiers). The I2C bus id is
  detected automatically, so the driver works with both the older and the newer I2C numbering of the nanoFramework
  firmware on the Pico targets (`BusId` tells which one was used).
- `PicoCalcNano.Display`: 320x320 display driver, 40x20 text screen with hardware scrolling, in-memory canvas
  (RGB565) and an 8x16 font (GNU Unifont, U+0020 to U+00FF).
- `PicoCalcNano.Console`: standalone console with line editing, history, key input and a graphics mode.
- `PicoCalcNano.SdCard`: SD card driver over SPI, with a FAT16 / FAT32 file system (list, read, write, delete,
  rename, create and remove folders). Pure C#, no native firmware support needed.
- `PicoCalcNano.Sound`: beeps, notes and melodies on the left and right speakers. Needs nanoFramework firmware
  CLR 1.18.0.96 or later (PWM clock divider fix, nf-interpreter #3623).

### Known issues

- SD card: writes are slow (a few KB/s) and exFAT is not supported.
- Console: `PicoCalcConsole` creates and owns its own display and keyboard. Do not create a `PicoCalcDisplay` or a
  `PicoCalcKeyboard` in the same program (the pins are already open); use `console.Display` instead.

[Unreleased]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/sdcard-v0.5.0...HEAD
[SdCard 0.5.0]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.6.0...sdcard-v0.5.0
[0.6.0]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.3.2...v0.4.0
[0.3.2]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.3.1...v0.3.2
[0.3.1]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/sydney680928/PicoCalcNanoFramework/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/sydney680928/PicoCalcNanoFramework/releases/tag/v0.1.0
