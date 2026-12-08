// Copyright 2026 Stéphane Sibué
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

// PicoCalc FAT16 / FAT32 file system on top of PicoCalcSdCard (read, write, delete, create folders, rename)
//
// What it does:
//   - finds the first FAT partition in the MBR (or a card formatted without partition table)
//   - lists directories and reads files, completely (ReadFile) or piece by piece (OpenRead / Seek / Read / CloseRead)
//   - long file names: read and created. A path can use the long name or the short 8.3 name, matching is
//     case-insensitive.
//   - paths use '/' (or '\'): "HELLO.TXT", "TEST/NOTE.TXT", "/" for the root
//
// Writing: WriteFile / WriteAllText create or replace a file, BeginFile / AppendFile / EndFile
// write a file piece by piece (for files that do not fit in memory), DeleteFile,
// CreateDirectory, DeleteDirectory (empty folders only), Rename (same folder). Folders grow when they are full
// (except the FAT16 root). Not supported: FAT12 (cards under 8 MB), exFAT.
// No clock on the Pico: the date stored in files is FileDate / FileTime (set them with SetTimestamp).
// The FAT32 "free clusters" hint is invalidated on the first write.
//
// NuGet package needed: PicoCalcNano.SdCard.
//
// Usage:
//     var sd = new PicoCalcSdCard();
//     sd.Init();
//     var fat = new PicoCalcFat(sd);
//     if (fat.Mount())
//     {
//         PicoCalcFatEntry[] files = fat.ListDirectory("/");
//         string text = fat.ReadAllText("HELLO.TXT");
//     }

using System;
using System.Collections;

namespace PicoCalcNano
{
    /// <summary>One file or directory found in a directory.</summary>
    public class PicoCalcFatEntry
    {
        /// <summary>Short 8.3 name, e.g. "MYPROG~1.BIN".</summary>
        public string Name = "";

        /// <summary>Name as a computer shows it, e.g. "My program.bin". Same as Name for a plain 8.3 name.</summary>
        public string LongName = "";

        public bool IsDirectory;
        public uint Size;
        public uint FirstCluster;
    }

    public class PicoCalcFat
    {
        private readonly PicoCalcSdCard _card;

        private readonly byte[] _sector = new byte[512];   // data / directory sector
        private readonly byte[] _fatBuf = new byte[512];   // one cached sector of the FAT
        private uint _fatCacheSector = 0xFFFFFFFF;

        private bool _mounted;
        private bool _fat32;
        private uint _sectorsPerCluster;
        private uint _fatStart;        // absolute sector of the first FAT
        private uint _rootDirStart;    // absolute sector of the FAT16 root directory
        private uint _rootDirSectors;  // size of the FAT16 root directory, in sectors
        private uint _dataStart;       // absolute sector of cluster 2
        private uint _rootCluster;     // FAT32 root directory cluster
        private uint _endMark;         // cluster values >= this one end a chain (or are bad)
        private uint _totalClusters;

        // Write support
        private readonly byte[] _wbuf = new byte[512];
        private bool _fatDirty;            // _fatBuf holds changes not yet written to the card
        private bool _fsInfoDone;
        private uint _partitionStart;
        private uint _numFats;
        private uint _fatSize;             // sectors per FAT
        private uint _fsInfoSector;
        private uint _freeHint = 2;        // where to start looking for free clusters
        private bool _slotFound;
        private uint _slotSector;
        private int _slotOffset;
        private readonly uint[] _runSector = new uint[MaxLfnEntries + 1];   // free entries found for a new name
        private readonly int[] _runOffset = new int[MaxLfnEntries + 1];
        private const int MaxLfnEntries = 20;
        private readonly uint[] _lfnSector = new uint[MaxLfnEntries];   // long-name entries just before the entry found
        private readonly int[] _lfnOffset = new int[MaxLfnEntries];
        private int _lfnCount;

        // Long name being rebuilt while a directory is read
        private char[] _longChars;
        private int _longNext;             // sequence number expected next (0 = all parts read, -1 = nothing usable)
        private int _longLength;
        private byte _longChecksum;
        private byte[] _slotName11;        // short name of the entry found by ScanDirectory
        private bool _itRoot16;
        private uint _itCluster;
        private uint _itIndex;
        private string _error = "";

        // File written piece by piece (BeginFile / AppendFile / EndFile)
        private readonly byte[] _pieceBuf = new byte[512];   // the sector being filled
        private bool _pieceOpen;
        private bool _pieceExists;          // the file existed: its old clusters are freed at the end
        private uint _pieceOldFirst;
        private uint _pieceEntrySector;
        private int _pieceEntryOffset;
        private uint _pieceParent;          // folder of a new file
        private string _pieceName;          // name of a new file
        private uint _pieceFirst;           // first cluster of the new data (0 = none yet)
        private uint _pieceCluster;         // cluster being filled (0 = none yet)
        private uint _pieceSector;          // sector in that cluster
        private int _pieceFill;             // bytes in _pieceBuf
        private uint _pieceTotal;           // bytes appended so far

        // File read piece by piece (OpenRead / Seek / Read / CloseRead)
        private bool _readOpen;
        private byte[] _readBuf;             // the sector being read, allocated while a file is open
        private uint _readBufSector;         // card sector held in _readBuf
        private uint _readFirst;             // first cluster of the file
        private uint _readSize;
        private uint _readPosition;
        private uint _readCluster;           // cluster number _readClusterIndex of the chain
        private uint _readClusterIndex;

        /// <summary>Largest file ReadFile will load in memory, in bytes (the Pico has little RAM).</summary>
        public int MaxReadSize = 65536;

        /// <summary>Date stored in files written by WriteFile (FAT format). Default: 2026-11-11.</summary>
        public ushort FileDate = 0x5D6B;

        /// <summary>Time stored in files written by WriteFile (FAT format).</summary>
        public ushort FileTime = 0;

        /// <summary>Sets the date and time stored in the files written afterwards.</summary>
        public void SetTimestamp(int year, int month, int day, int hour, int minute, int second)
        {
            FileDate = (ushort)(((year - 1980) << 9) | (month << 5) | day);
            FileTime = (ushort)((hour << 11) | (minute << 5) | (second / 2));
        }

        public string ErrorMessage { get { return _error; } }
        public string FatType { get { return _fat32 ? "FAT32" : "FAT16"; } }
        public bool IsMounted { get { return _mounted; } }
        public uint ClusterSizeBytes { get { return _sectorsPerCluster * 512; } }
        public uint TotalClusters { get { return _totalClusters; } }

        public PicoCalcFat(PicoCalcSdCard card)
        {
            _card = card;
        }

        /// <summary>Reads the partition table and the boot sector. Returns false on failure (see ErrorMessage).</summary>
        public bool Mount()
        {
            CloseRead();
            _mounted = false;
            _error = "";
            _fatCacheSector = 0xFFFFFFFF;

            if (!ReadSector(0, _sector))
            {
                return false;
            }

            if (_sector[510] != 0x55 || _sector[511] != 0xAA)
            {
                _error = "Block 0 has no 55 AA signature";
                return false;
            }

            uint partitionStart = 0;
            if (!LooksLikeBootSector(_sector))
            {
                // MBR: first FAT16 / FAT32 partition
                bool found = false;
                for (int i = 0; i < 4; i++)
                {
                    int offset = 446 + 16 * i;
                    byte type = _sector[offset + 4];
                    if (type == 0x04 || type == 0x06 || type == 0x0E || type == 0x0B || type == 0x0C)
                    {
                        partitionStart = U32(_sector, offset + 8);
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    _error = "No FAT16 / FAT32 partition found";
                    return false;
                }

                if (!ReadSector(partitionStart, _sector))
                {
                    return false;
                }

                if (_sector[510] != 0x55 || _sector[511] != 0xAA || !LooksLikeBootSector(_sector))
                {
                    _error = "Invalid partition boot sector";
                    return false;
                }
            }

            // BIOS Parameter Block
            uint bytesPerSector = U16(_sector, 11);
            _sectorsPerCluster = _sector[13];
            uint reserved = U16(_sector, 14);
            uint fats = _sector[16];
            uint rootEntries = U16(_sector, 17);
            uint totalSectors = U16(_sector, 19);
            uint fatSize = U16(_sector, 22);
            if (totalSectors == 0)
            {
                totalSectors = U32(_sector, 32);
            }

            if (fatSize == 0)
            {
                fatSize = U32(_sector, 36);
                _rootCluster = U32(_sector, 44);
            }

            if (bytesPerSector != 512 || _sectorsPerCluster == 0 || fats == 0 || fatSize == 0)
            {
                _error = "Invalid FAT parameters (bytes per sector = " + bytesPerSector + ")";
                return false;
            }

            _rootDirSectors = ((rootEntries * 32) + 511) / 512;
            uint dataOffset = reserved + fats * fatSize + _rootDirSectors;
            _totalClusters = (totalSectors - dataOffset) / _sectorsPerCluster;

            if (_totalClusters < 4085)
            {
                _error = "FAT12 is not supported";
                return false;
            }

            _fat32 = _totalClusters >= 65525;
            _numFats = fats;
            _fatSize = fatSize;
            _partitionStart = partitionStart;
            _fsInfoSector = _fat32 ? U16(_sector, 48) : 0;
            _fatDirty = false;
            _fsInfoDone = false;
            _freeHint = 2;
            _endMark = _fat32 ? 0x0FFFFFF7u : 0xFFF7u;

            _fatStart = partitionStart + reserved;
            _rootDirStart = _fatStart + fats * fatSize;
            _dataStart = partitionStart + dataOffset;

            _mounted = true;
            return true;
        }

        /// <summary>Lists a directory ("/" for the root). Returns null on error.</summary>
        public PicoCalcFatEntry[] ListDirectory(string path)
        {
            if (!CheckMounted())
            {
                return null;
            }

            PicoCalcFatEntry dir = Find(path);
            if (dir == null)
            {
                return null;
            }

            if (!dir.IsDirectory)
            {
                _error = "Not a folder: " + path;
                return null;
            }

            ArrayList list = ReadDirEntries(dir.FirstCluster);
            if (list == null)
            {
                return null;
            }

            return (PicoCalcFatEntry[])list.ToArray(typeof(PicoCalcFatEntry));
        }

        /// <summary>Returns information on a file or directory, or null if it does not exist.</summary>
        public PicoCalcFatEntry GetEntry(string path)
        {
            if (!CheckMounted())
            {
                return null;
            }

            return Find(path);
        }

        /// <summary>Reads a whole file (up to MaxReadSize bytes). Returns null on error.</summary>
        public byte[] ReadFile(string path)
        {
            if (!CheckMounted())
            {
                return null;
            }

            PicoCalcFatEntry entry = Find(path);
            if (entry == null)
            {
                return null;
            }

            if (entry.IsDirectory)
            {
                _error = "This is a folder: " + path;
                return null;
            }

            if (entry.Size > (uint)MaxReadSize)
            {
                _error = "File too big (" + entry.Size + " bytes, maximum " + MaxReadSize + ")";
                return null;
            }

            byte[] result = new byte[(int)entry.Size];
            int position = 0;
            uint remaining = entry.Size;
            uint cluster = entry.FirstCluster;

            while (remaining > 0 && cluster >= 2 && cluster < _endMark)
            {
                uint sector = ClusterToSector(cluster);
                for (uint i = 0; i < _sectorsPerCluster && remaining > 0; i++)
                {
                    if (!ReadSector(sector + i, _sector))
                    {
                        return null;
                    }

                    int count = remaining > 512 ? 512 : (int)remaining;
                    Array.Copy(_sector, 0, result, position, count);
                    position += count;
                    remaining -= (uint)count;
                }

                cluster = NextCluster(cluster);
            }

            if (remaining > 0)
            {
                _error = "Cluster chain ends before the end of the file";
                return null;
            }

            return result;
        }

        /// <summary>Reads a whole text file as UTF-8. Returns null on error.</summary>
        public string ReadAllText(string path)
        {
            byte[] data = ReadFile(path);
            if (data == null)
            {
                return null;
            }

            return DecodeUtf8(data);
        }

        // ---------------------------------------------------------------- reading piece by piece

        /// <summary>True between OpenRead and CloseRead.</summary>
        public bool IsReadOpen { get { return _readOpen; } }

        /// <summary>Size of the file opened by OpenRead, in bytes (0 if no file is open).</summary>
        public uint ReadLength { get { return _readOpen ? _readSize : 0; } }

        /// <summary>Position of the next byte that Read will return (0 if no file is open).</summary>
        public uint ReadPosition { get { return _readOpen ? _readPosition : 0; } }

        /// <summary>
        /// Opens a file to read it piece by piece, whatever its size (MaxReadSize does not apply). One file at a time:
        /// a file already opened for reading is closed. Returns false on failure (see ErrorMessage).
        /// </summary>
        public bool OpenRead(string path)
        {
            CloseRead();

            if (!CheckMounted())
            {
                return false;
            }

            PicoCalcFatEntry entry = Find(path);
            if (entry == null)
            {
                return false;
            }

            if (entry.IsDirectory)
            {
                _error = "This is a folder: " + path;
                return false;
            }

            _readBuf = new byte[512];
            _readBufSector = 0xFFFFFFFF;
            _readFirst = entry.FirstCluster;
            _readSize = entry.Size;
            _readPosition = 0;
            _readCluster = entry.FirstCluster;
            _readClusterIndex = 0;
            _readOpen = true;
            return true;
        }

        /// <summary>Moves to a position of the open file, from 0 to ReadLength (the end). Returns false otherwise.</summary>
        public bool Seek(uint position)
        {
            if (!CheckReadOpen())
            {
                return false;
            }

            if (position > _readSize)
            {
                _error = "Position " + position + " is after the end of the file (" + _readSize + " bytes)";
                return false;
            }

            _readPosition = position;
            return true;
        }

        /// <summary>Reads up to count bytes at the start of buffer. See Read(buffer, offset, count).</summary>
        public int Read(byte[] buffer, int count)
        {
            return Read(buffer, 0, count);
        }

        /// <summary>
        /// Reads up to count bytes from the current position into buffer, starting at offset, and moves forward.
        /// Returns the number of bytes read (less than count only at the end of the file, 0 at the end),
        /// or -1 on error (see ErrorMessage).
        /// </summary>
        public int Read(byte[] buffer, int offset, int count)
        {
            if (!CheckReadOpen())
            {
                return -1;
            }

            if (buffer == null || offset < 0 || count < 0 || offset > buffer.Length || count > buffer.Length - offset)
            {
                _error = "Invalid buffer, offset or count";
                return -1;
            }

            uint left = _readSize - _readPosition;
            if ((uint)count > left)
            {
                count = (int)left;
            }

            uint clusterSize = _sectorsPerCluster * 512;
            int done = 0;

            while (done < count)
            {
                uint index = _readPosition / clusterSize;
                if (!GoToReadCluster(index))
                {
                    return -1;
                }

                uint inCluster = _readPosition % clusterSize;
                uint sector = ClusterToSector(_readCluster) + inCluster / 512;
                if (sector != _readBufSector)
                {
                    _readBufSector = 0xFFFFFFFF;
                    if (!ReadSector(sector, _readBuf))
                    {
                        return -1;
                    }

                    _readBufSector = sector;
                }

                int inSector = (int)(inCluster % 512);
                int part = 512 - inSector;
                if (part > count - done)
                {
                    part = count - done;
                }

                Array.Copy(_readBuf, inSector, buffer, offset + done, part);
                done += part;
                _readPosition += (uint)part;
            }

            return done;
        }

        /// <summary>Closes the file opened by OpenRead and frees its buffer. Does nothing if no file is open.</summary>
        public void CloseRead()
        {
            _readOpen = false;
            _readBuf = null;
        }

        private bool CheckReadOpen()
        {
            if (_readOpen)
            {
                return true;
            }

            _error = "No file is open for reading";
            return false;
        }

        // Follows the cluster chain up to cluster number 'index' of the open file (from the start when going back).
        private bool GoToReadCluster(uint index)
        {
            if (index < _readClusterIndex)
            {
                _readCluster = _readFirst;
                _readClusterIndex = 0;
            }

            while (_readClusterIndex < index && _readCluster >= 2 && _readCluster < _endMark)
            {
                uint next = NextCluster(_readCluster);
                if (next == 0)
                {
                    break;
                }

                _readCluster = next;
                _readClusterIndex++;
            }

            if (_readClusterIndex == index && _readCluster >= 2 && _readCluster < _endMark)
            {
                return true;
            }

            _error = "Cluster chain ends before the end of the file";
            _readCluster = _readFirst;
            _readClusterIndex = 0;
            return false;
        }

        // UTF-8 decoder (no System.Text package needed). A byte that is not valid UTF-8 is kept as
        // a Latin-1 character; characters outside the 16-bit range come out as several characters.
        private static string DecodeUtf8(byte[] d)
        {
            char[] chars = new char[d.Length];
            int n = 0;
            int i = 0;

            if (d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF)
            {
                i = 3;   // skip the byte order mark
            }

            while (i < d.Length)
            {
                byte b = d[i];
                if (b < 0x80)
                {
                    chars[n++] = (char)b;
                    i++;
                }
                else if ((b & 0xE0) == 0xC0 && i + 1 < d.Length && (d[i + 1] & 0xC0) == 0x80)
                {
                    chars[n++] = (char)(((b & 0x1F) << 6) | (d[i + 1] & 0x3F));
                    i += 2;
                }
                else if ((b & 0xF0) == 0xE0 && i + 2 < d.Length && (d[i + 1] & 0xC0) == 0x80 && (d[i + 2] & 0xC0) == 0x80)
                {
                    chars[n++] = (char)(((b & 0x0F) << 12) | ((d[i + 1] & 0x3F) << 6) | (d[i + 2] & 0x3F));
                    i += 3;
                }
                else
                {
                    chars[n++] = (char)b;
                    i++;
                }
            }

            return new string(chars, 0, n);
        }

        // ---------------------------------------------------------------- directories

        // Finds the entry for a path. The root is returned as a directory with FirstCluster = 0.
        private PicoCalcFatEntry Find(string path)
        {
            PicoCalcFatEntry current = new PicoCalcFatEntry();
            current.IsDirectory = true;
            current.FirstCluster = 0;

            string[] parts = path.Split(new char[] { '/', '\\' });
            for (int p = 0; p < parts.Length; p++)
            {
                string part = parts[p];
                if (part.Length == 0)
                {
                    continue;
                }

                if (!current.IsDirectory)
                {
                    _error = "Not a folder: " + current.Name;
                    return null;
                }

                ArrayList entries = ReadDirEntries(current.FirstCluster);
                if (entries == null)
                {
                    return null;
                }

                PicoCalcFatEntry found = null;
                for (int i = 0; i < entries.Count; i++)
                {
                    PicoCalcFatEntry e = (PicoCalcFatEntry)entries[i];
                    if (SameName(e.LongName, part) || SameName(e.Name, part))
                    {
                        found = e;
                        break;
                    }
                }

                if (found == null)
                {
                    _error = "Not found: " + part;
                    return null;
                }

                current = found;
            }

            return current;
        }

        // Reads all entries of a directory. cluster = 0 means the root directory.
        private ArrayList ReadDirEntries(uint cluster)
        {
            ArrayList list = new ArrayList();
            ResetLongName();

            if (cluster == 0 && !_fat32)
            {
                // FAT16: the root directory is a fixed area before the data
                for (uint i = 0; i < _rootDirSectors; i++)
                {
                    if (!ReadSector(_rootDirStart + i, _sector))
                    {
                        return null;
                    }

                    if (!ParseDirSector(list))
                    {
                        break;
                    }
                }

                return list;
            }

            if (cluster == 0)
            {
                cluster = _rootCluster;
            }

            int guard = 0;
            bool more = true;
            while (more && cluster >= 2 && cluster < _endMark && guard < 100000)
            {
                uint sector = ClusterToSector(cluster);
                for (uint i = 0; i < _sectorsPerCluster; i++)
                {
                    if (!ReadSector(sector + i, _sector))
                    {
                        return null;
                    }

                    if (!ParseDirSector(list))
                    {
                        more = false;
                        break;
                    }
                }

                if (more)
                {
                    cluster = NextCluster(cluster);
                }

                guard++;
            }

            return list;
        }

        // Parses the 16 directory entries of _sector. Returns false when the end marker is reached.
        private bool ParseDirSector(ArrayList list)
        {
            for (int offset = 0; offset < 512; offset += 32)
            {
                byte first = _sector[offset];
                if (first == 0x00)
                {
                    return false;           // no more entries in this directory
                }

                if (first == 0xE5)
                {
                    ResetLongName();
                    continue;               // deleted
                }

                byte attributes = _sector[offset + 11];
                if (attributes == 0x0F)
                {
                    AddLongNamePart(offset);
                    continue;
                }

                if ((attributes & 0x08) != 0)
                {
                    ResetLongName();
                    continue;               // volume label
                }

                string longName = TakeLongName(offset);
                string name = ShortName(offset);
                if (name == "." || name == "..")
                {
                    continue;
                }

                PicoCalcFatEntry entry = new PicoCalcFatEntry();
                entry.Name = name;
                entry.LongName = longName != null ? longName : DisplayName(name, _sector[offset + 12]);
                entry.IsDirectory = (attributes & 0x10) != 0;
                entry.Size = U32(_sector, offset + 28);

                uint cluster = U16(_sector, offset + 26);
                if (_fat32)
                {
                    cluster |= U16(_sector, offset + 20) << 16;
                }

                entry.FirstCluster = cluster;
                list.Add(entry);
            }

            return true;
        }

        // Builds "NAME.EXT" from the 8 + 3 characters at _sector[offset]
        private string ShortName(int offset)
        {
            char[] chars = new char[12];
            int n = 0;

            int baseLength = 8;
            while (baseLength > 0 && _sector[offset + baseLength - 1] == 0x20)
            {
                baseLength--;
            }

            for (int i = 0; i < baseLength; i++)
            {
                byte b = _sector[offset + i];
                if (i == 0 && b == 0x05)
                {
                    b = 0xE5;
                }

                chars[n++] = (char)b;
            }

            int extLength = 3;
            while (extLength > 0 && _sector[offset + 8 + extLength - 1] == 0x20)
            {
                extLength--;
            }

            if (extLength > 0)
            {
                chars[n++] = '.';
                for (int i = 0; i < extLength; i++)
                {
                    chars[n++] = (char)_sector[offset + 8 + i];
                }
            }

            return new string(chars, 0, n);
        }


        // ---------------------------------------------------------------- long names

        private void ResetLongName()
        {
            _longNext = -1;
        }

        // One long-name entry of _sector. The parts come last first, just before the short entry.
        private void AddLongNamePart(int offset)
        {
            int sequence = _sector[offset] & 0x1F;
            byte checksum = _sector[offset + 13];

            if ((_sector[offset] & 0x40) != 0 && sequence >= 1 && sequence <= MaxLfnEntries)
            {
                if (_longChars == null)
                {
                    _longChars = new char[MaxLfnEntries * 13];
                }

                _longChecksum = checksum;
                _longNext = sequence;
                _longLength = sequence * 13;
            }

            if (_longNext <= 0 || sequence != _longNext || checksum != _longChecksum)
            {
                ResetLongName();
                return;
            }

            int start = (sequence - 1) * 13;
            for (int i = 0; i < 13; i++)
            {
                char c = (char)U16(_sector, offset + LongCharOffset(i));
                _longChars[start + i] = c;

                if (c == 0 && start + i < _longLength)
                {
                    _longLength = start + i;
                }
            }

            _longNext--;
        }

        // Position of character i (0 to 12) in a long-name entry
        private static int LongCharOffset(int i)
        {
            if (i < 5)
            {
                return 1 + 2 * i;
            }

            return i < 11 ? 14 + 2 * (i - 5) : 28 + 2 * (i - 11);
        }

        // The long name of the short entry at _sector[offset], or null if it has none (or a damaged one)
        private string TakeLongName(int offset)
        {
            bool complete = _longNext == 0;
            ResetLongName();

            if (!complete || _longLength == 0)
            {
                return null;
            }

            byte sum = 0;
            for (int i = 0; i < 11; i++)
            {
                sum = (byte)((((sum & 1) != 0) ? 0x80 : 0) + (sum >> 1) + _sector[offset + i]);
            }

            if (sum != _longChecksum)
            {
                return null;
            }

            for (int i = 0; i < _longLength; i++)
            {
                // characters outside the 16-bit range are not supported: the short name is used
                if (_longChars[i] >= 0xD800 && _longChars[i] <= 0xDFFF)
                {
                    return null;
                }
            }

            return new string(_longChars, 0, _longLength);
        }

        // A short name with the "lower case" marks that Windows uses for names such as "notes.txt"
        private static string DisplayName(string shortName, byte caseFlags)
        {
            if ((caseFlags & 0x18) == 0)
            {
                return shortName;
            }

            char[] chars = shortName.ToCharArray();
            int dot = shortName.IndexOf('.');

            for (int i = 0; i < chars.Length; i++)
            {
                bool lower = dot >= 0 && i > dot ? (caseFlags & 0x10) != 0 : (caseFlags & 0x08) != 0;
                if (lower && chars[i] >= 'A' && chars[i] <= 'Z')
                {
                    chars[i] = (char)(chars[i] + 32);
                }
            }

            return new string(chars);
        }

        // Case-insensitive comparison, accented Latin letters included
        private static bool SameName(string a, string b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }

            for (int i = 0; i < a.Length; i++)
            {
                if (Upper(a[i]) != Upper(b[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static char Upper(char c)
        {
            if ((c >= 'a' && c <= 'z') || (c >= 0xE0 && c <= 0xFE && c != 0xF7))
            {
                return (char)(c - 32);
            }

            return c;
        }

        // Names that can be created (the rules of Windows)
        private static bool ValidLongName(string name)
        {
            if (name == null || name.Length == 0 || name.Length > 255 || name == "." || name == "..")
            {
                return false;
            }

            char last = name[name.Length - 1];
            if (last == ' ' || last == '.')
            {
                return false;
            }

            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c < 0x20 || (c >= 0xD800 && c <= 0xDFFF) || "\\/:*?\"<>|".IndexOf(c) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        // True if the name can be stored as a short entry alone: 8.3, with each part in a single case.
        private static bool IsPlainShortName(string name, out byte caseFlags)
        {
            caseFlags = 0;
            if (ToShortName(name) == null)
            {
                return false;
            }

            int dot = name.LastIndexOf('.');
            bool baseLower = false, baseUpper = false, extLower = false, extUpper = false;

            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool lower = c >= 'a' && c <= 'z';
                bool upper = c >= 'A' && c <= 'Z';

                if (dot >= 0 && i > dot)
                {
                    extLower |= lower;
                    extUpper |= upper;
                }
                else
                {
                    baseLower |= lower;
                    baseUpper |= upper;
                }
            }

            if ((baseLower && baseUpper) || (extLower && extUpper))
            {
                return false;
            }

            caseFlags = (byte)((baseLower ? 0x08 : 0) | (extLower ? 0x10 : 0));
            return true;
        }

        // Number of directory entries needed for a name (long-name parts + the short entry)
        private static int EntriesFor(string name)
        {
            byte caseFlags;
            return IsPlainShortName(name, out caseFlags) ? 1 : (name.Length + 12) / 13 + 1;
        }

        // Checks a new name and makes sure the folder has room for it
        private bool ReserveName(uint dirCluster, string name)
        {
            if (!ValidLongName(name))
            {
                _error = "Invalid name: " + name;
                return false;
            }

            return FindFreeRun(dirCluster, EntriesFor(name));
        }

        // Finds 'count' consecutive free entries (_runSector / _runOffset), adding clusters to the folder if needed
        private bool FindFreeRun(uint dirCluster, int count)
        {
            int found = 0;
            bool ended = false;           // the end marker has been passed: everything after it is free
            bool root16 = dirCluster == 0 && !_fat32;
            uint cluster = dirCluster == 0 ? _rootCluster : dirCluster;

            while (true)
            {
                uint sectors = root16 ? _rootDirSectors : _sectorsPerCluster;
                uint first = root16 ? _rootDirStart : ClusterToSector(cluster);

                for (uint i = 0; i < sectors; i++)
                {
                    if (!ReadSector(first + i, _sector))
                    {
                        return false;
                    }

                    for (int offset = 0; offset < 512; offset += 32)
                    {
                        ended |= _sector[offset] == 0x00;

                        if (!ended && _sector[offset] != 0xE5)
                        {
                            found = 0;
                            continue;
                        }

                        _runSector[found] = first + i;
                        _runOffset[found] = offset;
                        found++;

                        if (found == count)
                        {
                            return true;
                        }
                    }
                }

                if (root16)
                {
                    _error = "The root folder is full";
                    return false;
                }

                uint next = NextCluster(cluster);
                if (next == 0)
                {
                    return false;
                }

                if (next >= _endMark)
                {
                    next = GrowDirectory(cluster);
                    if (next == 0)
                    {
                        return false;
                    }

                    ended = true;
                }

                cluster = next;
            }
        }

        // Adds an empty cluster after the last one of a folder. Returns it, or 0 on error.
        private uint GrowDirectory(uint last)
        {
            if (!InvalidateFsInfo())
            {
                return 0;
            }

            uint[] allocated = AllocateClusters(1);
            if (allocated == null)
            {
                return 0;
            }

            uint cluster = allocated[0];
            for (int k = 0; k < 512; k++)
            {
                _wbuf[k] = 0;
            }

            // Empty it before it becomes part of the folder
            for (uint i = 0; i < _sectorsPerCluster; i++)
            {
                if (!WriteSector(ClusterToSector(cluster) + i, _wbuf))
                {
                    return 0;
                }
            }

            if (!SetFat(cluster, _fat32 ? 0x0FFFFFFFu : 0xFFFFu) || !SetFat(last, cluster) || !FlushFat())
            {
                return 0;
            }

            return cluster;
        }

        // A short entry with everything but the name
        private byte[] NewEntry(byte attributes, uint cluster, uint size)
        {
            byte[] entry = new byte[32];
            entry[11] = attributes;
            PutU16(entry, 14, FileTime);
            PutU16(entry, 16, FileDate);
            PutU16(entry, 18, FileDate);
            PutU16(entry, 20, _fat32 ? (cluster >> 16) : 0);
            PutU16(entry, 22, FileTime);
            PutU16(entry, 24, FileDate);
            PutU16(entry, 26, cluster & 0xFFFF);
            PutU32(entry, 28, size);
            return entry;
        }

        private bool CreateEntry(uint dirCluster, string name, byte[] entry)
        {
            return CreateEntry(dirCluster, name, entry, 0xFFFFFFFF, 0);
        }

        // Writes the long-name parts (if needed) and the short entry. The entry at skipSector / skipOffset is about
        // to be removed (rename): its short name can be used again.
        private bool CreateEntry(uint dirCluster, string name, byte[] entry, uint skipSector, int skipOffset)
        {
            byte caseFlags;
            bool plain = IsPlainShortName(name, out caseFlags);
            byte[] name11 = plain ? ToShortName(name) : FindAlias(dirCluster, name, skipSector, skipOffset);
            if (name11 == null)
            {
                return false;
            }

            int count = EntriesFor(name);
            if (!FindFreeRun(dirCluster, count))
            {
                return false;
            }

            Array.Copy(name11, 0, entry, 0, 11);
            entry[12] = caseFlags;
            byte checksum = ShortNameChecksum(name11);

            // The parts are stored last first, the short entry at the end
            for (int n = 0; n < count; n++)
            {
                if (n == 0 || _runSector[n] != _runSector[n - 1])
                {
                    if (!ReadSector(_runSector[n], _sector))
                    {
                        return false;
                    }
                }

                int offset = _runOffset[n];

                if (n == count - 1)
                {
                    Array.Copy(entry, 0, _sector, offset, 32);
                }
                else
                {
                    FillLongEntry(offset, name, count - 1 - n, n == 0, checksum);
                }

                if (n == count - 1 || _runSector[n + 1] != _runSector[n])
                {
                    if (!WriteSector(_runSector[n], _sector))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // Long-name entry number 'sequence' (from 1) of a name, in _sector
        private void FillLongEntry(int offset, string name, int sequence, bool last, byte checksum)
        {
            for (int i = 0; i < 32; i++)
            {
                _sector[offset + i] = 0;
            }

            _sector[offset] = (byte)(last ? sequence | 0x40 : sequence);
            _sector[offset + 11] = 0x0F;
            _sector[offset + 13] = checksum;

            int start = (sequence - 1) * 13;
            for (int i = 0; i < 13; i++)
            {
                // the name, then one 0, then 0xFFFF
                int p = start + i;
                uint c = p < name.Length ? name[p] : (p == name.Length ? 0u : 0xFFFFu);
                PutU16(_sector, offset + LongCharOffset(i), c);
            }
        }

        // The 8.3 alias of a long name: the name itself if it is a free 8.3 name, otherwise "BASE~1.EXT"
        private byte[] FindAlias(uint dirCluster, string name, uint skipSector, int skipOffset)
        {
            byte[] direct = ToShortName(name);
            if (direct != null)
            {
                bool used;
                if (!ShortNameUsed(dirCluster, direct, skipSector, skipOffset, out used))
                {
                    return null;
                }

                if (!used)
                {
                    return direct;
                }
            }

            int start = 0;
            while (start < name.Length && (name[start] == '.' || name[start] == ' '))
            {
                start++;
            }

            int dot = name.LastIndexOf('.');
            if (dot < start)
            {
                dot = -1;
            }

            byte[] baseChars = AliasPart(name, start, dot < 0 ? name.Length : dot, 8);
            byte[] extension = dot < 0 ? new byte[0] : AliasPart(name, dot + 1, name.Length, 3);

            for (int number = 1; number < 1000000; number++)
            {
                string tail = "~" + number;
                int keep = 8 - tail.Length;
                if (keep > baseChars.Length)
                {
                    keep = baseChars.Length;
                }

                byte[] alias = new byte[11];
                for (int i = 0; i < 11; i++)
                {
                    alias[i] = 0x20;
                }

                Array.Copy(baseChars, 0, alias, 0, keep);
                for (int i = 0; i < tail.Length; i++)
                {
                    alias[keep + i] = (byte)tail[i];
                }

                Array.Copy(extension, 0, alias, 8, extension.Length);

                bool used;
                if (!ShortNameUsed(dirCluster, alias, skipSector, skipOffset, out used))
                {
                    return null;
                }

                if (!used)
                {
                    return alias;
                }
            }

            _error = "No free short name for " + name;
            return null;
        }

        // Up to 'max' characters of name[from..to] made valid for a short name (spaces and dots removed)
        private static byte[] AliasPart(string name, int from, int to, int max)
        {
            byte[] part = new byte[max];
            int n = 0;

            for (int i = from; i < to && n < max; i++)
            {
                char c = Upper(name[i]);
                if (c != ' ' && c != '.')
                {
                    part[n++] = (byte)(ValidNameChar(c) ? c : '_');
                }
            }

            byte[] result = new byte[n];
            Array.Copy(part, result, n);
            return result;
        }

        private bool ShortNameUsed(uint dirCluster, byte[] name11, uint skipSector, int skipOffset, out bool used)
        {
            used = false;
            IterStart(dirCluster);

            uint sector;
            while ((sector = IterNext()) != 0xFFFFFFFF)
            {
                if (!ReadSector(sector, _sector))
                {
                    return false;
                }

                for (int offset = 0; offset < 512; offset += 32)
                {
                    if (_sector[offset] == 0x00)
                    {
                        return true;
                    }

                    if (_sector[offset] == 0xE5 || _sector[offset + 11] == 0x0F ||
                        (sector == skipSector && offset == skipOffset))
                    {
                        continue;
                    }

                    int i = 0;
                    while (i < 11 && _sector[offset + i] == name11[i])
                    {
                        i++;
                    }

                    if (i == 11)
                    {
                        used = true;
                        return true;
                    }
                }
            }

            return true;
        }

        // ---------------------------------------------------------------- writing

        /// <summary>Creates a file, or replaces it if it exists (e.g. "NOTE.TXT" or "My notes/Shopping list.txt";
        /// the parent folder must exist). Returns false on error (see ErrorMessage).</summary>
        public bool WriteFile(string path, byte[] data)
        {
            if (!CheckMounted())
            {
                return false;
            }

            if (data == null)
            {
                _error = "Data is null";
                return false;
            }

            // Split into parent folder and file name
            string[] parts = path.Split(new char[] { '/', '\\' });
            int last = -1;
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                if (parts[i].Length > 0)
                {
                    last = i;
                    break;
                }
            }

            if (last < 0)
            {
                _error = "Empty path";
                return false;
            }

            string fileName = parts[last];
            string parent = "";
            for (int i = 0; i < last; i++)
            {
                if (parts[i].Length > 0)
                {
                    parent += parts[i] + "/";
                }
            }

            PicoCalcFatEntry dir = Find(parent);
            if (dir == null)
            {
                return false;
            }

            if (!dir.IsDirectory)
            {
                _error = "Not a folder: " + parent;
                return false;
            }

            if (!InvalidateFsInfo())
            {
                return false;
            }

            if (!ScanDirectory(dir.FirstCluster, fileName))
            {
                return false;
            }

            bool exists = _slotFound;
            uint entrySector = 0;
            int entryOffset = 0;
            uint oldFirst = 0;

            if (exists)
            {
                entrySector = _slotSector;
                entryOffset = _slotOffset;

                if (!ReadSector(entrySector, _sector))
                {
                    return false;
                }

                byte attributes = _sector[entryOffset + 11];
                if ((attributes & 0x10) != 0)
                {
                    _error = "This is a folder: " + fileName;
                    return false;
                }

                if ((attributes & 0x01) != 0)
                {
                    _error = "File is read-only: " + fileName;
                    return false;
                }

                // The old content is only freed once the new one is in place
                oldFirst = U16(_sector, entryOffset + 26);
                if (_fat32)
                {
                    oldFirst |= U16(_sector, entryOffset + 20) << 16;
                }
            }
            else
            {
                // Make room for the name first: the folder may have to grow
                if (!ReserveName(dir.FirstCluster, fileName))
                {
                    return false;
                }
            }

            // Find the clusters first: if the card is full, nothing has been changed
            uint clusterBytes = _sectorsPerCluster * 512;
            uint needed = ((uint)data.Length + clusterBytes - 1) / clusterBytes;
            uint[] clusters = null;
            uint firstCluster = 0;

            if (needed > 0)
            {
                clusters = AllocateClusters(needed);
                if (clusters == null)
                {
                    return false;
                }

                firstCluster = clusters[0];
            }

            // Data and FAT first, directory entry last
            bool written = WriteClusters(data, clusters) && FlushFat() &&
                (exists ? UpdateEntry(entrySector, entryOffset, firstCluster, (uint)data.Length)
                        : CreateEntry(dir.FirstCluster, fileName, NewEntry(0x20, firstCluster, (uint)data.Length)));

            if (!written)
            {
                // Give the new clusters back, the old file is untouched
                string message = _error;
                FreeChain(firstCluster);
                FlushFat();
                _error = message;
                return false;
            }

            // The directory now points to the new data: the clusters of the replaced file can be freed
            if (oldFirst >= 2)
            {
                return FreeChain(oldFirst) && FlushFat();
            }

            return true;
        }

        // Links the clusters in the FAT and writes the data in them (clusters is null for an empty file)
        private bool WriteClusters(byte[] data, uint[] clusters)
        {
            if (clusters == null)
            {
                return true;
            }

            uint endOfChain = _fat32 ? 0x0FFFFFFFu : 0xFFFFu;
            for (int i = 0; i < clusters.Length; i++)
            {
                if (!SetFat(clusters[i], i + 1 < clusters.Length ? clusters[i + 1] : endOfChain))
                {
                    return false;
                }
            }

            int position = 0;
            for (int c = 0; c < clusters.Length; c++)
            {
                uint sector = ClusterToSector(clusters[c]);
                for (uint i = 0; i < _sectorsPerCluster && position < data.Length; i++)
                {
                    for (int k = 0; k < 512; k++)
                    {
                        _wbuf[k] = 0;
                    }

                    int count = data.Length - position;
                    if (count > 512)
                    {
                        count = 512;
                    }

                    Array.Copy(data, position, _wbuf, 0, count);
                    if (!WriteSector(sector + i, _wbuf))
                    {
                        return false;
                    }

                    position += 512;
                }
            }

            return true;
        }

        // Points an existing entry to new content
        private bool UpdateEntry(uint sector, int offset, uint firstCluster, uint size)
        {
            if (!ReadSector(sector, _sector))
            {
                return false;
            }

            PutU16(_sector, offset + 18, FileDate);
            PutU16(_sector, offset + 20, _fat32 ? (firstCluster >> 16) : 0);
            PutU16(_sector, offset + 22, FileTime);
            PutU16(_sector, offset + 24, FileDate);
            PutU16(_sector, offset + 26, firstCluster & 0xFFFF);
            PutU32(_sector, offset + 28, size);
            return WriteSector(sector, _sector);
        }

        /// <summary>
        /// Starts writing a file piece by piece, for a file that does not fit in memory (a screenshot of 200 KB, a log):
        /// BeginFile, then AppendFile as many times as you want, then EndFile. The file is created (or replaced) by EndFile:
        /// until then an existing file with the same name is untouched. Same names as WriteFile (the parent folder
        /// must exist). Returns false on error (see ErrorMessage). Only one file can be open; do not write, delete or
        /// rename anything else until EndFile or AbortFile (reading is fine).
        /// </summary>
        public bool BeginFile(string path)
        {
            if (!CheckMounted())
            {
                return false;
            }

            if (_pieceOpen)
            {
                _error = "A file is already open (call EndFile or AbortFile)";
                return false;
            }

            PicoCalcFatEntry parent;
            string name;
            if (!Locate(path, out parent, out name))
            {
                return false;
            }

            if (!InvalidateFsInfo())
            {
                return false;
            }

            _pieceExists = _slotFound;
            _pieceOldFirst = 0;

            if (_slotFound)
            {
                _pieceEntrySector = _slotSector;
                _pieceEntryOffset = _slotOffset;

                if (!ReadSector(_pieceEntrySector, _sector))
                {
                    return false;
                }

                byte attributes = _sector[_pieceEntryOffset + 11];
                if ((attributes & 0x10) != 0)
                {
                    _error = "This is a folder: " + path;
                    return false;
                }

                if ((attributes & 0x01) != 0)
                {
                    _error = "File is read-only: " + path;
                    return false;
                }

                _pieceOldFirst = U16(_sector, _pieceEntryOffset + 26);
                if (_fat32)
                {
                    _pieceOldFirst |= U16(_sector, _pieceEntryOffset + 20) << 16;
                }
            }
            else
            {
                // Checks the name and makes room for it now, so that EndFile does not fail for that
                if (!ReserveName(parent.FirstCluster, name))
                {
                    return false;
                }
            }

            _pieceParent = parent.FirstCluster;
            _pieceName = name;
            _pieceFirst = 0;
            _pieceCluster = 0;
            _pieceSector = 0;
            _pieceFill = 0;
            _pieceTotal = 0;
            _pieceOpen = true;
            return true;
        }

        /// <summary>
        /// Adds the first 'count' bytes of 'data' to the file opened by BeginFile. On an error the file is abandoned
        /// (the clusters it took are freed, an existing file is untouched), false is returned and nothing is left open.
        /// </summary>
        public bool AppendFile(byte[] data, int count)
        {
            if (!_pieceOpen)
            {
                _error = "No file is open (call BeginFile)";
                return false;
            }

            if (data == null || count < 0 || count > data.Length)
            {
                _error = "Invalid data or count";
                AbortFile();
                return false;
            }

            int position = 0;
            while (position < count)
            {
                int n = 512 - _pieceFill;
                if (n > count - position)
                {
                    n = count - position;
                }

                Array.Copy(data, position, _pieceBuf, _pieceFill, n);
                _pieceFill += n;
                position += n;

                if (_pieceFill == 512 && !FlushPiece())
                {
                    string message = _error;
                    AbortFile();
                    _error = message;
                    return false;
                }
            }

            _pieceTotal += (uint)count;
            return true;
        }

        /// <summary>Finishes the file: writes the last sector, the FAT, then the directory entry. Returns false on error.</summary>
        public bool EndFile()
        {
            if (!_pieceOpen)
            {
                _error = "No file is open (call BeginFile)";
                return false;
            }

            if (_pieceFill > 0)
            {
                for (int i = _pieceFill; i < 512; i++)
                {
                    _pieceBuf[i] = 0;
                }

                if (!FlushPiece())
                {
                    string message = _error;
                    AbortFile();
                    _error = message;
                    return false;
                }
            }

            // FAT first, directory entry last
            if (!FlushFat() || !WritePieceEntry())
            {
                string message = _error;
                AbortFile();
                _error = message;
                return false;
            }

            _pieceOpen = false;

            // The directory now points to the new data: the clusters of the replaced file can be freed
            if (_pieceExists && _pieceOldFirst >= 2)
            {
                if (!FreeChain(_pieceOldFirst) || !FlushFat())
                {
                    return false;
                }
            }

            return true;
        }

        private bool WritePieceEntry()
        {
            if (!_pieceExists)
            {
                return CreateEntry(_pieceParent, _pieceName, NewEntry(0x20, _pieceFirst, _pieceTotal));
            }

            return UpdateEntry(_pieceEntrySector, _pieceEntryOffset, _pieceFirst, _pieceTotal);
        }

        /// <summary>
        /// Abandons the file opened by BeginFile: the clusters it took are freed and an existing file with the same name is
        /// left as it was. Does nothing (returns true) when no file is open.
        /// </summary>
        public bool AbortFile()
        {
            if (!_pieceOpen)
            {
                return true;
            }

            _pieceOpen = false;
            bool ok = FreeChain(_pieceFirst);
            return FlushFat() && ok;
        }

        /// <summary>True between BeginFile and EndFile / AbortFile.</summary>
        public bool IsFileOpen { get { return _pieceOpen; } }

        // Writes the full sector _pieceBuf into the file, taking a new cluster when the current one is full
        private bool FlushPiece()
        {
            if (_pieceCluster == 0 || _pieceSector >= _sectorsPerCluster)
            {
                uint[] allocated = AllocateClusters(1);
                if (allocated == null)
                {
                    return false;
                }

                uint cluster = allocated[0];
                if (!SetFat(cluster, _fat32 ? 0x0FFFFFFFu : 0xFFFFu))
                {
                    return false;
                }

                if (_pieceCluster != 0)
                {
                    if (!SetFat(_pieceCluster, cluster))
                    {
                        return false;
                    }
                }
                else
                {
                    _pieceFirst = cluster;
                }

                _pieceCluster = cluster;
                _pieceSector = 0;
            }

            if (!WriteSector(ClusterToSector(_pieceCluster) + _pieceSector, _pieceBuf))
            {
                return false;
            }

            _pieceSector++;
            _pieceFill = 0;
            return true;
        }

        /// <summary>Creates or replaces a text file, encoded as UTF-8.</summary>
        public bool WriteAllText(string path, string text)
        {
            return WriteFile(path, EncodeUtf8(text));
        }

        /// <summary>Deletes a file.</summary>
        public bool DeleteFile(string path)
        {
            if (!CheckMounted())
            {
                return false;
            }

            PicoCalcFatEntry parent;
            string name;
            if (!Locate(path, out parent, out name))
            {
                return false;
            }

            if (!_slotFound)
            {
                _error = "Not found: " + path;
                return false;
            }

            return RemoveEntry(_slotName11, false);
        }

        /// <summary>Deletes an EMPTY folder.</summary>
        public bool DeleteDirectory(string path)
        {
            if (!CheckMounted())
            {
                return false;
            }

            PicoCalcFatEntry parent;
            string name;
            if (!Locate(path, out parent, out name))
            {
                return false;
            }

            if (!_slotFound)
            {
                _error = "Not found: " + path;
                return false;
            }

            return RemoveEntry(_slotName11, true);
        }

        /// <summary>Creates a folder. The parent folder must exist.</summary>
        public bool CreateDirectory(string path)
        {
            if (!CheckMounted())
            {
                return false;
            }

            PicoCalcFatEntry parent;
            string name;
            if (!Locate(path, out parent, out name))
            {
                return false;
            }

            if (_slotFound)
            {
                _error = "Already exists: " + path;
                return false;
            }

            uint parentCluster = parent.FirstCluster;   // 0 for the root, as required by ".."

            if (!InvalidateFsInfo() || !ReserveName(parentCluster, name))
            {
                return false;
            }

            uint[] allocated = AllocateClusters(1);
            if (allocated == null)
            {
                return false;
            }

            uint cluster = allocated[0];
            if (!SetFat(cluster, _fat32 ? 0x0FFFFFFFu : 0xFFFFu))
            {
                return false;
            }

            if (!FlushFat())
            {
                return false;
            }

            // The whole cluster is written: "." and ".." first, then zeros (no stale entries left behind)
            uint firstSector = ClusterToSector(cluster);
            for (uint i = 0; i < _sectorsPerCluster; i++)
            {
                for (int k = 0; k < 512; k++)
                {
                    _wbuf[k] = 0;
                }

                if (i == 0)
                {
                    FillDotEntry(_wbuf, 0, false, cluster);
                    FillDotEntry(_wbuf, 32, true, parentCluster);
                }

                if (!WriteSector(firstSector + i, _wbuf))
                {
                    return false;
                }
            }

            // Directory entry last
            return CreateEntry(parentCluster, name, NewEntry(0x10, cluster, 0));
        }

        /// <summary>Renames a file or folder inside its folder. newName is a bare name (no path).</summary>
        public bool Rename(string path, string newName)
        {
            if (!CheckMounted())
            {
                return false;
            }

            PicoCalcFatEntry parent;
            string oldName;
            if (!Locate(path, out parent, out oldName))
            {
                return false;
            }

            if (!_slotFound)
            {
                _error = "Not found: " + path;
                return false;
            }

            if (!ValidLongName(newName))
            {
                _error = "Invalid new name: " + newName;
                return false;
            }

            // Remember where the entry and its long name are
            uint oldSector = _slotSector;
            int oldOffset = _slotOffset;
            byte[] oldName11 = _slotName11;
            int oldParts = _lfnCount;
            uint[] partSector = new uint[oldParts];
            int[] partOffset = new int[oldParts];
            Array.Copy(_lfnSector, partSector, oldParts);
            Array.Copy(_lfnOffset, partOffset, oldParts);

            // The new name must not exist yet (unless it is this very entry: a change of case)
            if (!ScanDirectory(parent.FirstCluster, newName))
            {
                return false;
            }

            if (_slotFound && (_slotSector != oldSector || _slotOffset != oldOffset))
            {
                _error = "Already exists: " + newName;
                return false;
            }

            if (!InvalidateFsInfo() || !ReadSector(oldSector, _sector))
            {
                return false;
            }

            // The new entry keeps the attributes, dates, clusters and size of the old one
            byte[] entry = new byte[32];
            Array.Copy(_sector, oldOffset, entry, 0, 32);

            // The new name is written first, the old one is removed afterwards
            if (!CreateEntry(parent.FirstCluster, newName, entry, oldSector, oldOffset))
            {
                return false;
            }

            _lfnCount = oldParts;
            Array.Copy(partSector, _lfnSector, oldParts);
            Array.Copy(partOffset, _lfnOffset, oldParts);

            if (!DeleteLfnEntries(oldName11) || !ReadSector(oldSector, _sector))
            {
                return false;
            }

            _sector[oldOffset] = 0xE5;
            return WriteSector(oldSector, _sector);
        }

        // Removes the entry found by the last ScanDirectory (a file, or an empty folder)
        private bool RemoveEntry(byte[] name11, bool directory)
        {
            uint sector = _slotSector;
            int offset = _slotOffset;

            if (!ReadSector(sector, _sector))
            {
                return false;
            }

            byte attributes = _sector[offset + 11];
            bool isDirectory = (attributes & 0x10) != 0;
            if (isDirectory != directory)
            {
                _error = directory ? "Not a folder" : "This is a folder (use DeleteDirectory)";
                return false;
            }

            if ((attributes & 0x01) != 0)
            {
                _error = "Read-only";
                return false;
            }

            uint first = U16(_sector, offset + 26);
            if (_fat32)
            {
                first |= U16(_sector, offset + 20) << 16;
            }

            if (directory)
            {
                ArrayList content = ReadDirEntries(first);
                if (content == null)
                {
                    return false;
                }

                if (content.Count > 0)
                {
                    _error = "The folder is not empty";
                    return false;
                }
            }

            if (!InvalidateFsInfo())
            {
                return false;
            }

            if (!FreeChain(first))
            {
                return false;
            }

            if (!FlushFat())
            {
                return false;
            }

            if (!DeleteLfnEntries(name11))
            {
                return false;
            }

            if (!ReadSector(sector, _sector))
            {
                return false;
            }

            _sector[offset] = 0xE5;
            return WriteSector(sector, _sector);
        }

        // Marks as deleted the long-name entries recorded by the last ScanDirectory, if they belong to name11
        private bool DeleteLfnEntries(byte[] name11)
        {
            byte checksum = ShortNameChecksum(name11);
            for (int i = 0; i < _lfnCount; i++)
            {
                if (!ReadSector(_lfnSector[i], _wbuf))
                {
                    return false;
                }

                if (_wbuf[_lfnOffset[i] + 13] == checksum)
                {
                    _wbuf[_lfnOffset[i]] = 0xE5;
                    if (!WriteSector(_lfnSector[i], _wbuf))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static byte ShortNameChecksum(byte[] name11)
        {
            byte sum = 0;
            for (int i = 0; i < 11; i++)
            {
                sum = (byte)((((sum & 1) != 0) ? 0x80 : 0) + (sum >> 1) + name11[i]);
            }

            return sum;
        }

        // The "." and ".." entries of a new folder
        private void FillDotEntry(byte[] buffer, int offset, bool twoDots, uint cluster)
        {
            for (int i = 0; i < 11; i++)
            {
                buffer[offset + i] = 0x20;
            }

            buffer[offset] = 0x2E;
            if (twoDots)
            {
                buffer[offset + 1] = 0x2E;
            }

            buffer[offset + 11] = 0x10;
            PutU16(buffer, offset + 14, FileTime);
            PutU16(buffer, offset + 16, FileDate);
            PutU16(buffer, offset + 18, FileDate);
            PutU16(buffer, offset + 20, _fat32 ? (cluster >> 16) : 0);
            PutU16(buffer, offset + 22, FileTime);
            PutU16(buffer, offset + 24, FileDate);
            PutU16(buffer, offset + 26, cluster & 0xFFFF);
        }

        // Splits "A/B/C.TXT" into the parent folder path ("A/B/") and the last name ("C.TXT")
        private bool SplitPath(string path, out string parentPath, out string name)
        {
            parentPath = "";
            name = "";

            string[] parts = path.Split(new char[] { '/', '\\' });
            int last = -1;
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                if (parts[i].Length > 0)
                {
                    last = i;
                    break;
                }
            }

            if (last < 0)
            {
                _error = "Empty path";
                return false;
            }

            name = parts[last];
            for (int i = 0; i < last; i++)
            {
                if (parts[i].Length > 0)
                {
                    parentPath += parts[i] + "/";
                }
            }

            return true;
        }

        // Finds the parent folder of a path and scans it for the last name (results in _slot* / _free* / _lfn*)
        private bool Locate(string path, out PicoCalcFatEntry parent, out string fileName)
        {
            parent = null;
            fileName = null;

            string parentPath;
            if (!SplitPath(path, out parentPath, out fileName))
            {
                return false;
            }

            parent = Find(parentPath);
            if (parent == null)
            {
                return false;
            }

            if (!parent.IsDirectory)
            {
                _error = "Not a folder: " + parentPath;
                return false;
            }

            return ScanDirectory(parent.FirstCluster, fileName);
        }

        // Frees a whole cluster chain in the FAT
        private bool FreeChain(uint cluster)
        {
            // The file opened for reading is deleted or replaced: its clusters can be reused, close it.
            if (_readOpen && cluster >= 2 && cluster == _readFirst)
            {
                CloseRead();
            }

            int guard = 0;
            while (cluster >= 2 && cluster < _endMark && guard < 1000000)
            {
                uint next;
                if (!TryGetFat(cluster, out next))
                {
                    return false;
                }

                if (!SetFat(cluster, 0))
                {
                    return false;
                }

                cluster = next;
                guard++;
            }

            return true;
        }

        // Finds 'count' free clusters (not yet marked as used). Returns null if the card is full.
        private uint[] AllocateClusters(uint count)
        {
            uint[] result = new uint[count];
            uint found = 0;
            uint lastCluster = _totalClusters + 1;
            uint cluster = _freeHint;
            if (cluster < 2 || cluster > lastCluster)
            {
                cluster = 2;
            }

            uint scanned = 0;
            while (found < count && scanned < _totalClusters)
            {
                uint value;
                if (!TryGetFat(cluster, out value))
                {
                    return null;
                }

                if (value == 0)
                {
                    result[found] = cluster;
                    found++;
                }

                cluster++;
                if (cluster > lastCluster)
                {
                    cluster = 2;
                }

                scanned++;
            }

            if (found < count)
            {
                _error = "Card full";
                return null;
            }

            _freeHint = cluster;
            return result;
        }

        private bool TryGetFat(uint cluster, out uint value)
        {
            value = 0;
            uint offset = _fat32 ? cluster * 4 : cluster * 2;
            uint sector = _fatStart + offset / 512;
            int index = (int)(offset % 512);

            if (!LoadFatSector(sector))
            {
                return false;
            }

            value = _fat32 ? (U32(_fatBuf, index) & 0x0FFFFFFF) : U16(_fatBuf, index);
            return true;
        }

        private bool SetFat(uint cluster, uint value)
        {
            uint offset = _fat32 ? cluster * 4 : cluster * 2;
            uint sector = _fatStart + offset / 512;
            int index = (int)(offset % 512);

            if (!LoadFatSector(sector))
            {
                return false;
            }

            if (_fat32)
            {
                uint old = U32(_fatBuf, index);
                PutU32(_fatBuf, index, (old & 0xF0000000u) | (value & 0x0FFFFFFFu));
            }
            else
            {
                PutU16(_fatBuf, index, value);
            }

            _fatDirty = true;
            return true;
        }

        // FAT32 only: the "free clusters" counters in the FSInfo sector become wrong when we allocate
        // clusters, so mark them unknown (0xFFFFFFFF) once, before the first write.
        private bool InvalidateFsInfo()
        {
            if (_fsInfoDone)
            {
                return true;
            }

            if (_fat32 && _fsInfoSector != 0 && _fsInfoSector != 0xFFFF)
            {
                uint sector = _partitionStart + _fsInfoSector;
                if (!ReadSector(sector, _wbuf))
                {
                    return false;
                }

                if (U32(_wbuf, 0) == 0x41615252 && U32(_wbuf, 484) == 0x61417272)
                {
                    for (int i = 488; i < 496; i++)
                    {
                        _wbuf[i] = 0xFF;
                    }

                    if (!WriteSector(sector, _wbuf))
                    {
                        return false;
                    }
                }
            }

            _fsInfoDone = true;
            return true;
        }

        // Looks for a name (long or short) in a directory: sets _slotFound/_slotSector/_slotOffset/_slotName11
        // and the places of its long-name parts (_lfn*) if it exists.
        private bool ScanDirectory(uint dirCluster, string name)
        {
            _slotFound = false;
            _lfnCount = 0;
            ResetLongName();
            IterStart(dirCluster);

            bool ended = false;
            while (!ended)
            {
                uint sector = IterNext();
                if (sector == 0xFFFFFFFF)
                {
                    break;
                }

                if (!ReadSector(sector, _sector))
                {
                    return false;
                }

                for (int offset = 0; offset < 512; offset += 32)
                {
                    byte first = _sector[offset];
                    if (first == 0x00)
                    {
                        ended = true;
                        break;
                    }

                    if (first == 0xE5)
                    {
                        _lfnCount = 0;
                        ResetLongName();
                        continue;
                    }

                    byte attributes = _sector[offset + 11];
                    if (attributes == 0x0F)
                    {
                        // long file name entry: remember it, it belongs to the short entry that follows
                        if ((first & 0x40) != 0)
                        {
                            _lfnCount = 0;
                        }

                        AddLongNamePart(offset);
                        if (_lfnCount < MaxLfnEntries)
                        {
                            _lfnSector[_lfnCount] = sector;
                            _lfnOffset[_lfnCount] = offset;
                            _lfnCount++;
                        }

                        continue;
                    }

                    if ((attributes & 0x08) != 0)
                    {
                        _lfnCount = 0;
                        ResetLongName();
                        continue;
                    }

                    string longName = TakeLongName(offset);
                    string shortName = ShortName(offset);

                    if (first != (byte)'.' && ((longName != null && SameName(longName, name)) || SameName(shortName, name)))
                    {
                        _slotFound = true;
                        _slotSector = sector;
                        _slotOffset = offset;
                        _slotName11 = new byte[11];
                        Array.Copy(_sector, offset, _slotName11, 0, 11);
                        ended = true;
                        break;
                    }

                    _lfnCount = 0;
                }
            }

            return true;
        }

        // Sector-by-sector walk through a directory (root area of FAT16, or cluster chain)
        private void IterStart(uint cluster)
        {
            _itIndex = 0;
            if (cluster == 0 && !_fat32)
            {
                _itRoot16 = true;
            }
            else
            {
                _itRoot16 = false;
                _itCluster = cluster == 0 ? _rootCluster : cluster;
            }
        }

        // Next directory sector, or 0xFFFFFFFF at the end
        private uint IterNext()
        {
            if (_itRoot16)
            {
                if (_itIndex >= _rootDirSectors)
                {
                    return 0xFFFFFFFF;
                }

                uint rootSector = _rootDirStart + _itIndex;
                _itIndex++;
                return rootSector;
            }

            if (_itCluster < 2 || _itCluster >= _endMark)
            {
                return 0xFFFFFFFF;
            }

            uint sector = ClusterToSector(_itCluster) + _itIndex;
            _itIndex++;
            if (_itIndex >= _sectorsPerCluster)
            {
                _itIndex = 0;
                _itCluster = NextCluster(_itCluster);
            }

            return sector;
        }

        // "note.txt" -> 11 bytes "NOTE    TXT" (null if the name is not a valid 8.3 name)
        private static byte[] ToShortName(string name)
        {
            string upper = name.ToUpper();
            int dot = upper.LastIndexOf('.');
            string baseName = dot < 0 ? upper : upper.Substring(0, dot);
            string extension = dot < 0 ? "" : upper.Substring(dot + 1);

            if (baseName.Length == 0 || baseName.Length > 8 || extension.Length > 3)
            {
                return null;
            }

            byte[] result = new byte[11];
            for (int i = 0; i < 11; i++)
            {
                result[i] = 0x20;
            }

            for (int i = 0; i < baseName.Length; i++)
            {
                if (!ValidNameChar(baseName[i]))
                {
                    return null;
                }

                result[i] = (byte)baseName[i];
            }

            for (int i = 0; i < extension.Length; i++)
            {
                if (!ValidNameChar(extension[i]))
                {
                    return null;
                }

                result[8 + i] = (byte)extension[i];
            }

            return result;
        }

        private static bool ValidNameChar(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '~'
                || c == '$' || c == '!' || c == '#' || c == '%' || c == '&' || c == '(' || c == ')' || c == '@' || c == '^';
        }

        // Note: nanoFramework strings are UTF-8 inside, so text[i] and text.Length walk the string from the
        // start (cost grows with the square of the length). We therefore work on a char array.
        private static byte[] EncodeUtf8(string text)
        {
            char[] chars = text.ToCharArray();

            int length = 0;
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                length += c < 0x80 ? 1 : (c < 0x800 ? 2 : 3);
            }

            byte[] result = new byte[length];
            int n = 0;
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (c < 0x80)
                {
                    result[n++] = (byte)c;
                }
                else if (c < 0x800)
                {
                    result[n++] = (byte)(0xC0 | (c >> 6));
                    result[n++] = (byte)(0x80 | (c & 0x3F));
                }
                else
                {
                    result[n++] = (byte)(0xE0 | (c >> 12));
                    result[n++] = (byte)(0x80 | ((c >> 6) & 0x3F));
                    result[n++] = (byte)(0x80 | (c & 0x3F));
                }
            }

            return result;
        }

        private static void PutU16(byte[] b, int offset, uint value)
        {
            b[offset] = (byte)value;
            b[offset + 1] = (byte)(value >> 8);
        }

        private static void PutU32(byte[] b, int offset, uint value)
        {
            b[offset] = (byte)value;
            b[offset + 1] = (byte)(value >> 8);
            b[offset + 2] = (byte)(value >> 16);
            b[offset + 3] = (byte)(value >> 24);
        }

        // ---------------------------------------------------------------- FAT and sectors

        private uint ClusterToSector(uint cluster)
        {
            return _dataStart + (cluster - 2) * _sectorsPerCluster;
        }

        // Next cluster of a chain (>= _endMark when it ends, 0 on read error)
        private uint NextCluster(uint cluster)
        {
            uint offset = _fat32 ? cluster * 4 : cluster * 2;
            uint sector = _fatStart + offset / 512;
            int index = (int)(offset % 512);

            if (!LoadFatSector(sector))
            {
                return 0;
            }

            if (_fat32)
            {
                return U32(_fatBuf, index) & 0x0FFFFFFF;
            }

            return U16(_fatBuf, index);
        }

        // Makes _fatBuf hold the given FAT sector (writes the previous one back first if it was changed)
        private bool LoadFatSector(uint sector)
        {
            if (sector == _fatCacheSector)
            {
                return true;
            }

            if (!FlushFat())
            {
                return false;
            }

            _fatCacheSector = 0xFFFFFFFF;
            if (!ReadSector(sector, _fatBuf))
            {
                return false;
            }

            _fatCacheSector = sector;
            return true;
        }

        // Writes the cached FAT sector to every copy of the FAT, if it was changed
        private bool FlushFat()
        {
            if (!_fatDirty)
            {
                return true;
            }

            for (uint k = 0; k < _numFats; k++)
            {
                if (!WriteSector(_fatCacheSector + k * _fatSize, _fatBuf))
                {
                    return false;
                }
            }

            _fatDirty = false;
            return true;
        }

        private bool WriteSector(uint sector, byte[] buffer)
        {
            if (_card.WriteBlock(sector, buffer))
            {
                return true;
            }

            _error = "Write of sector " + sector + " : " + _card.ErrorMessage;
            return false;
        }

        private bool ReadSector(uint sector, byte[] buffer)
        {
            if (_card.ReadBlock(sector, buffer))
            {
                return true;
            }

            _error = "Read of sector " + sector + " : " + _card.ErrorMessage;
            return false;
        }

        private bool CheckMounted()
        {
            if (_mounted)
            {
                return true;
            }

            _error = "File system not mounted (call Mount)";
            return false;
        }

        private static bool LooksLikeBootSector(byte[] b)
        {
            return (b[0] == 0xEB || b[0] == 0xE9) && U16(b, 11) == 512 && b[13] != 0;
        }

        private static uint U16(byte[] b, int offset)
        {
            return (uint)(b[offset] | (b[offset + 1] << 8));
        }

        private static uint U32(byte[] b, int offset)
        {
            return (uint)b[offset] | ((uint)b[offset + 1] << 8) | ((uint)b[offset + 2] << 16) | ((uint)b[offset + 3] << 24);
        }
    }
}
