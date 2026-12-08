# SD card (`PicoCalcSdCard` and `PicoCalcFat`)

Two layers, in two files:

1. **`PicoCalcSdCard`** talks to the card over SPI: initialisation, card type and capacity, read and write of
   512-byte blocks.
2. **`PicoCalcFat`** is a FAT16 / FAT32 file system on top of it: list folders, read, write, delete and rename
   files, create and delete folders.

- Source files: `PicoCalcSdCard.cs`, `PicoCalcFat.cs`
- NuGet packages: `nanoFramework.System.Device.Gpio`, `nanoFramework.System.Device.Spi`
- Independent of the display, keyboard and console
- Validated on a 1 GB SD v1 card (FAT16) and on a 64 GB SDXC card formatted as FAT32, with `chkdsk` clean after reads,
  writes, deletions, folder creation and renaming

## Why this driver?

nanoFramework ships `nanoFramework.System.IO.FileSystem`, but on the firmware tested here (`PICO2_RP2350_W`,
CLR 1.18.0.84) it could not mount an SD card over SPI on the PicoCalc slot. This driver is written in pure C#,
needs no native support from the firmware (only the SPI and GPIO drivers), and gives you a FAT16 / FAT32 file system
on the SD slot. It was not tested on the `PICO_RP2040` firmware with the built-in file system, so the statement above
only covers the Pico 2 W.

## Hardware

The PicoCalc has a **full-size SD** slot on SPI0:

| Signal | Pin |
|---|---|
| MISO | GP16 |
| CS | GP17 (driven by the driver) |
| SCK | GP18 |
| MOSI | GP19 |
| nanoFramework SPI bus id | **1** (ids are 1-based on RP2040 / RP2350; id 2 is the display) |

## On an ESP32-S3

The driver was also tested on a Waveshare ESP32-S3-Pico in the PicoCalc (SPI2, chip select GPIO 41, see
[esp32-s3.md](esp32-s3.md)): a 1 GB SD v1 card (FAT16) and a 64 GB SDXC card (FAT32) pass 20 write, read-back and compare
cycles of 100,000 bytes, at about 50 KB/s write and 100 KB/s read. The native `SDCard` of the ESP32 firmware is about
ten times faster, but it did not mount the 1 GB card, so this driver stays useful there for standard capacity cards.

## Supported cards and formats

| Card | Notes |
|---|---|
| SD v1, standard capacity (up to 2 GB) | Byte addressing, usually FAT16. Detected as `SdV1` |
| SD v2 standard capacity | `SdV2` |
| SDHC (4 to 32 GB) | Block addressing, usually FAT32. `SdHc` |
| SDXC (more than 32 GB) | Works at the protocol level (reported as `SdHc`) **if formatted FAT32**. Cards of this size come formatted as exFAT, which is not supported: reformat them as FAT32 |

The partition table must be a classic MBR (or the card has no partition table at all). FAT12 (cards under about 8 MB)
and exFAT are not supported. To format a card larger than 32 GB as FAT32, Windows needs a third-party tool (for
example guiformat or the SD Association formatter); macOS offers "MS-DOS (FAT)" with the "Master Boot Record"
scheme; on Linux use `mkfs.vfat -F 32`.

## Quick start

```csharp
var sd = new PicoCalcSdCard();
if (!sd.Init())
{
    Debug.WriteLine("Card error: " + sd.ErrorMessage);
    return;
}
Debug.WriteLine(sd.CardType + ", " + (sd.CapacityBytes / (1024 * 1024)) + " MB");

var fat = new PicoCalcFat(sd);
if (!fat.Mount())
{
    Debug.WriteLine("File system error: " + fat.ErrorMessage);
    return;
}

foreach (PicoCalcFatEntry entry in fat.ListDirectory("/"))
{
    Debug.WriteLine((entry.IsDirectory ? "[DIR] " : "") + entry.Name + "  " + entry.Size);
}

string text = fat.ReadAllText("HELLO.TXT");
fat.WriteAllText("NOTE.TXT", "Written by the PicoCalc\r\n");
```

Every operation returns `false` or `null` on failure and sets `ErrorMessage`: no exception is thrown for card or
file system errors.

## `PicoCalcSdCard`

| Member | Description |
|---|---|
| `PicoCalcSdCard()` | Data clock 10 MHz |
| `PicoCalcSdCard(int dataClockFrequency)` | Other data clock (25 MHz is the limit for old cards) |
| `static int SpiBusId` | nanoFramework SPI bus id, default `1` |
| `static int PinCs` | GPIO number of the chip select, default `17`. Set it **before** creating the driver when another board sits in the socket, see [esp32-s3.md](esp32-s3.md) |
| `Init()` | Initialises the card (CMD0, CMD8, ACMD41, OCR, CSD), then switches to the data clock. Returns `false` on failure |
| `CardType` | `SdV1`, `SdV2`, `SdHc` or `Unknown` |
| `CapacityBytes`, `BlockCount` | Read from the CSD register |
| `ReadBlock(uint block, byte[] buffer)` | Reads one 512-byte block (the buffer must be at least 512 bytes) |
| `WriteBlock(uint block, byte[] buffer)` | Writes one 512-byte block. **Overwrites data on the card** |
| `ErrorMessage` | Text of the last error |
| `Dispose()` | Releases the SPI bus and the CS pin |

If `Init()` fails, the message lists what happened at each clock tried (250 kHz, then 100 kHz, then 500 kHz).

## `PicoCalcFat`

### Mounting

| Member | Description |
|---|---|
| `PicoCalcFat(PicoCalcSdCard card)` | The card must be initialised |
| `Mount()` | Reads the partition table and the boot sector, finds the first FAT16 / FAT32 partition |
| `FatType` | `"FAT16"` or `"FAT32"` |
| `ClusterSizeBytes`, `TotalClusters` | Geometry |
| `IsMounted` | State |
| `ErrorMessage` | Text of the last error |

### Reading

| Member | Description |
|---|---|
| `ListDirectory(path)` | Returns a `PicoCalcFatEntry[]` (`LongName`, `Name`, `IsDirectory`, `Size`, `FirstCluster`), or `null`. `"/"` is the root |
| `GetEntry(path)` | Information on one file or folder, or `null` if it does not exist |
| `ReadFile(path)` | The whole file as `byte[]`, or `null`. Limited to `MaxReadSize` bytes (default 65 536) |
| `ReadAllText(path)` | The whole file decoded as UTF-8, or `null` |
| `MaxReadSize` | Largest file loaded in memory. Raise it if you have the RAM |
| `OpenRead(path)`, `Seek(position)`, `Read(buffer, count)`, `CloseRead()` | Read a file piece by piece, see below |

### Reading a file piece by piece

`ReadFile` needs the whole file in memory. To read a big file, or only a part of a file, open it and read it in pieces:

```csharp
if (!fat.OpenRead("DATA.BIN"))
{
    Debug.WriteLine(fat.ErrorMessage);
    return;
}

byte[] block = new byte[1024];
int n;
while ((n = fat.Read(block, block.Length)) > 0)
{
    // ... use the first 'n' bytes of 'block' ...
}

if (n < 0)
{
    Debug.WriteLine(fat.ErrorMessage);
}

fat.CloseRead();
```

| Member | Description |
|---|---|
| `OpenRead(path)` | Opens a file of any size (`MaxReadSize` does not apply). Returns `false` on failure |
| `Read(buffer, count)`, `Read(buffer, offset, count)` | Reads up to `count` bytes and moves forward. Returns the number of bytes read (less than `count` only at the end of the file, `0` at the end), or `-1` on error |
| `Seek(position)` | Moves to a position, from `0` to `ReadLength`. Returns `false` beyond the end |
| `ReadLength`, `ReadPosition` | Size of the open file and position of the next byte |
| `CloseRead()` | Closes the file and frees its 512-byte buffer |
| `IsReadOpen` | `true` between `OpenRead` and `CloseRead` |

- **One file at a time** for reading: `OpenRead` closes the previous one. A file can be read this way while another one
  is written with `BeginFile` / `AppendFile` (to copy a file, for instance).
- Deleting or replacing the file that is open for reading closes it. `Mount` closes it too.
- Moving forward is cheap. Moving **backwards** to an earlier cluster follows the chain again from the start of the file.

### Writing

| Member | Description |
|---|---|
| `WriteFile(path, byte[] data)` | Creates the file, or replaces it if it exists. The parent folder must exist |
| `WriteAllText(path, string text)` | Same, with UTF-8 text |
| `BeginFile(path)`, `AppendFile(byte[] data, int count)`, `EndFile()`, `AbortFile()`, `IsFileOpen` | Write a file piece by piece, see below |
| `DeleteFile(path)` | Deletes a file and frees its clusters |
| `CreateDirectory(path)` | Creates a folder (with its `.` and `..` entries) |
| `DeleteDirectory(path)` | Deletes an **empty** folder (refused otherwise) |
| `Rename(path, newName)` | Renames a file or folder inside its folder. `newName` is a bare name, no path |
| `FileDate`, `FileTime`, `SetTimestamp(y, m, d, h, min, s)` | Date and time stored in the files that are written |

Paths use `/` or `\`, relative to the root: `"HELLO.TXT"`, `"TEST/NOTE.TXT"`. Matching is case-insensitive.

### Writing a file piece by piece

`WriteFile` needs the whole file in memory. For a file that is too big for that (a 200 KB screenshot, a long log), write it
in pieces:

```csharp
if (!fat.BeginFile("DATA.BIN"))
{
    Debug.WriteLine(fat.ErrorMessage);
    return;
}

byte[] block = new byte[1024];
for (int i = 0; i < 100; i++)
{
    // ... fill 'block' ...
    if (!fat.AppendFile(block, block.Length))
    {
        Debug.WriteLine(fat.ErrorMessage);   // the file has been abandoned, nothing is left open
        return;
    }
}

if (!fat.EndFile())
{
    Debug.WriteLine(fat.ErrorMessage);
}
```

| Member | Description |
|---|---|
| `BeginFile(path)` | Starts a file (same names and rules as `WriteFile`). An existing file with the same name is not touched until `EndFile` |
| `AppendFile(data, count)` | Adds the first `count` bytes of `data` (any size, even 1 byte). The bytes are grouped in a 512-byte sector before they go to the card, and a cluster is taken from the FAT each time one is full |
| `EndFile()` | Writes the last sector, the FAT, then the directory entry, and frees the clusters of the file it replaces |
| `AbortFile()` | Abandons the file: its clusters are freed and an existing file with that name stays as it was. Does nothing if no file is open |
| `IsFileOpen` | `true` between `BeginFile` and `EndFile` / `AbortFile` |

- If `AppendFile` fails (card full, write error), the file is abandoned for you: `ErrorMessage` says why and
  `IsFileOpen` is `false`.
- The file only exists in the directory after `EndFile`. If the power goes off before, the clusters taken so far are
  lost (a disk check on a computer gives them back), and a file that was being replaced is intact.
- **One file at a time**, and no other write operation (`WriteFile`, `DeleteFile`, `Rename`...) between `BeginFile`
  and `EndFile`. Reading is fine.
- To receive a stream from code that gives a file piece by piece (a `PicoCalcBmpSink`, for instance), call
  `AppendFile` from the method that receives the pieces.

### Names

- **Long names** are read and created, like on a computer: `fat.WriteAllText("My notes/Shopping list.txt", text)`.
  Up to 255 characters, accented letters included. Not allowed: `\ / : * ? " < > |`, control characters, a name ending
  with a space or a dot, and characters outside the 16-bit range (emoji).
- A `PicoCalcFatEntry` gives both: `LongName` (`"Shopping list.txt"`, the one to display) and `Name`, the short 8.3
  alias (`"SHOPPI~1.TXT"`). A path accepts either, and matching is case-insensitive.
- A name that fits 8.3 with each part in a single case (`NOTE.TXT`, `notes.txt`) takes a single directory entry, as on
  Windows. Other names take one more entry for every 13 characters.
- **Folders grow** when they are full. The one exception is the root folder of a **FAT16** card, whose size is fixed
  when the card is formatted (usually 512 entries): put your files in sub-folders.
- Long paths use memory: listing a folder of many long names takes more RAM than before.

### Date and time

The Pico has no clock. Files get the date in `FileDate` / `FileTime` (default: 2026-11-11 00:00). Call
`SetTimestamp` to set it, for example from a clock you read over the network (the Pico W firmware includes SNTP).

## Behaviour and limits

- **Not thread-safe:** use one thread, or put a lock around every call.
- **Only the first FAT16 / FAT32 partition** is used. FAT12 and exFAT are not supported.
- **Writes are ordered for safety:** the data first, then the FAT (both copies), then the directory entry last.
  A power cut in the middle of a write can still leave an incomplete file; do not remove the card or the power
  during a write.
- **Replacing a file** (`WriteFile`, or `BeginFile` ... `EndFile`) writes the new content before freeing the old one,
  so the card needs room for both. If there is not enough, the call fails and the old file is kept.
- **FAT32:** the first write marks the "free clusters" counters of the FSInfo sector as unknown, so a computer will
  recompute them. This is normal.
- **Cards swapped or removed:** after changing the card, call `Init()` and `Mount()` again.

### Performance (Pico 2 W, 10 MHz data clock)

Reads are fast, writes are slow because each block is written with several SPI calls and old cards need time per
block:

| Operation | Time |
|---|---|
| List a folder, read a small file | about 0.25 s |
| Write a small file | about 1 s |
| Delete a file | about 1 s |
| Create a folder (the whole 16 KB cluster is written) | about 5 s |
| Write a 34 KB text file and read it back | about 20 s |

Speeding up the writes is planned for a later version.

## Pitfalls found on the way

1. **Some SPI clocks read the card's answers shifted by one bit** on this firmware (150, 200, 300 and 400 kHz: CMD0
   answers `00` instead of `01`), while 100 kHz, 250 kHz and everything from 500 kHz up read correctly. The driver
   therefore initialises at 250 kHz and falls back to 100 kHz, then 500 kHz.
2. **Never open GP16 (MISO) as a GPIO** in the same program before using the SPI bus: the pin loses its SPI function
   and the card seems to answer only zeros.
3. **If the card answers CMD0 but nothing after it,** take the card out and put it back in firmly (a loose contact,
   or a card left in a odd state by a computer). Then run the program again.
4. **Large strings are very slow in nanoFramework:** strings are stored as UTF-8, so `text[i]` and `text.Length`
   walk the string from the start (the cost grows with the square of the length). To process a large text, convert it
   first with `ToCharArray()` (the driver does this when writing). Avoid building large texts with `+=` too.
5. **Memory:** `WriteAllText` of a 34 000-character text needs the string (twice its length in bytes) and its UTF-8 copy.
   For large files build a `byte[]` and call `WriteFile` instead, or write the file piece by piece with `BeginFile`,
   `AppendFile` and `EndFile`, which never need more than one sector of memory.
