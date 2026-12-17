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

// PicoCalc PSRAM driver (8 MB, 1-bit SPI) for .NET nanoFramework
//
// Tested with a Waveshare ESP32-S3-Pico seated in the PicoCalc. On the Raspberry Pi Pico / Pico 2 the PSRAM pins
// do not match the hardware SPI functions, so this driver cannot reach the chip there.
//
// The SPI bus is only held between Open() and the Dispose() of the object it returns, so it can be shared with
// the SD card: the application supplies two callbacks that route the bus pins to the PSRAM and back.
//
// NuGet package needed: nanoFramework.System.Device.Spi
//
// Usage:
//     var psram = new PicoCalcPsram(UsePsramPins, UseSdPins);
//     if (psram.Init())
//     {
//         using (psram.Open())
//         {
//             psram.Write(0, data, 0, data.Length);
//         }
//     }

using System;
using System.Device.Spi;
using System.Threading;

namespace PicoCalcNano
{
    /// <summary>Raw access to an external memory.</summary>
    public interface IPsramDevice
    {
        /// <summary>Size of the memory, in bytes.</summary>
        int Size { get; }

        /// <summary>Reads count bytes starting at address into buffer[offset..].</summary>
        void Read(int address, byte[] buffer, int offset, int count);

        /// <summary>Writes count bytes from buffer[offset..] starting at address.</summary>
        void Write(int address, byte[] buffer, int offset, int count);
    }

    /// <summary>How transfers are split.</summary>
    public enum PicoCalcPsramMode
    {
        /// <summary>Short packets: 8 us of clock per chip select. tCEM (8 us) is not guaranteed, as the software-driven chip select stays low a bit longer. Slow.</summary>
        Safe,

        /// <summary>1024-byte packets, about 20 times faster, but outside of the chip's specification (tCEM).</summary>
        Fast
    }

    /// <summary>Called by the driver to route the SPI bus pins (to the PSRAM, or back to their other user).</summary>
    public delegate void PicoCalcPsramBusHandler();

    /// <summary>Driver for the 8 MB PSRAM of the PicoCalc. Not thread safe.</summary>
    public class PicoCalcPsram : IPsramDevice
    {
        /// <summary>SPI bus id (nanoFramework ids are 1-based).</summary>
        public static int SpiBusId = 2;

        /// <summary>Chip select GPIO. Default: GPIO 4 of the ESP32-S3-Pico (GP20 of the PicoCalc socket).</summary>
        public static int PinCs = 4;

        private const int ClockFrequency = 40000000;
        private const int PageSize = 1024;
        private const int ReadHeader = 5;    // fast read 0x0B: opcode, 3 address bytes, 1 dummy byte
        private const int WriteHeader = 4;   // 0x02: opcode, 3 address bytes
        private const int SafePayload = 35;  // 40 bytes on the wire = 8 us at 40 MHz

        private readonly PicoCalcPsramBusHandler _acquire;
        private readonly PicoCalcPsramBusHandler _release;
        private SpiDevice _spi;
        private PicoCalcPsramMode _mode = PicoCalcPsramMode.Safe;
        private int _payload = SafePayload;

        // Only the full-packet frames are kept. Shorter ones (the tail of a transfer) are allocated on demand,
        // so memory use does not grow with the variety of transfer sizes.
        private byte[] _readTx;
        private byte[] _readRx;
        private byte[] _writeTx;

        /// <summary>For a bus that is not shared: no pin switching.</summary>
        public PicoCalcPsram() : this(null, null)
        {
        }

        /// <param name="acquire">Called by Open() before the bus is used: route the pins to the PSRAM.</param>
        /// <param name="release">Called when the bus is given back: route the pins to their other user. Can be null.</param>
        public PicoCalcPsram(PicoCalcPsramBusHandler acquire, PicoCalcPsramBusHandler release)
        {
            _acquire = acquire;
            _release = release;
            ErrorMessage = "";
        }

        public int Size { get { return 8 * 1024 * 1024; } }

        public bool IsOpen { get { return _spi != null; } }

        public string ErrorMessage { get; private set; }

        /// <summary>Safe by default. Can be changed at any time.</summary>
        public PicoCalcPsramMode Mode
        {
            get { return _mode; }
            set
            {
                if (value == _mode) return;

                _mode = value;
                _payload = value == PicoCalcPsramMode.Fast ? PageSize : SafePayload;
                _readTx = null;
                _readRx = null;
                _writeTx = null;
            }
        }

        /// <summary>
        /// Resets the chip and checks that it answers. Call it once, before the first Open().
        /// Returns false on failure (see ErrorMessage). The bus is given back before returning.
        /// </summary>
        public bool Init()
        {
            ErrorMessage = "";

            try
            {
                using (Open())
                {
                    _spi.Write(new byte[] { 0x66 });
                    _spi.Write(new byte[] { 0x99 });
                    Thread.Sleep(10);

                    var tx = new byte[] { 0x9F, 0, 0, 0, 0, 0 };
                    var rx = new byte[6];
                    _spi.TransferFullDuplex(tx, rx);

                    if (rx[4] != 0x0D || rx[5] != 0x5D)
                    {
                        ErrorMessage = "PSRAM not found (ID 0x" + rx[4].ToString("X2") + " 0x" + rx[5].ToString("X2") + ", expected 0x0D 0x5D)";
                        return false;
                    }
                }

                return true;
            }
            catch (Exception e)
            {
                ErrorMessage = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        /// <summary>Takes the bus. Dispose the returned object (with a using block) to give it back.</summary>
        public IDisposable Open()
        {
            if (_spi != null) throw new InvalidOperationException();

            try
            {
                if (_acquire != null) _acquire();

                _spi = SpiDevice.Create(new SpiConnectionSettings(SpiBusId, PinCs)
                {
                    ClockFrequency = ClockFrequency,
                    Mode = SpiMode.Mode0
                });
            }
            catch
            {
                if (_release != null) _release();
                throw;
            }

            return new Session(this);
        }

        private void Close()
        {
            try
            {
                _spi.Dispose();
            }
            finally
            {
                _spi = null;
                if (_release != null) _release();
            }
        }

        private class Session : IDisposable
        {
            private PicoCalcPsram _owner;

            public Session(PicoCalcPsram owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                if (_owner == null) return;

                PicoCalcPsram owner = _owner;
                _owner = null;
                owner.Close();
            }
        }

        public void Read(int address, byte[] buffer, int offset, int count)
        {
            Check(address, buffer, offset, count);

            while (count > 0)
            {
                int n = Next(address, count);
                byte[] tx, rx;

                if (n == _payload)
                {
                    if (_readTx == null)
                    {
                        _readTx = new byte[ReadHeader + n];
                        _readRx = new byte[ReadHeader + n];
                    }

                    tx = _readTx;
                    rx = _readRx;
                }
                else
                {
                    tx = new byte[ReadHeader + n];
                    rx = new byte[ReadHeader + n];
                }

                tx[0] = 0x0B;
                tx[1] = (byte)(address >> 16);
                tx[2] = (byte)(address >> 8);
                tx[3] = (byte)address;

                _spi.TransferFullDuplex(tx, rx);
                Array.Copy(rx, ReadHeader, buffer, offset, n);

                address += n; offset += n; count -= n;
            }
        }

        public void Write(int address, byte[] buffer, int offset, int count)
        {
            Check(address, buffer, offset, count);

            while (count > 0)
            {
                int n = Next(address, count);
                byte[] tx;

                if (n == _payload)
                {
                    if (_writeTx == null) _writeTx = new byte[WriteHeader + n];
                    tx = _writeTx;
                }
                else
                {
                    tx = new byte[WriteHeader + n];
                }

                tx[0] = 0x02;
                tx[1] = (byte)(address >> 16);
                tx[2] = (byte)(address >> 8);
                tx[3] = (byte)address;
                Array.Copy(buffer, offset, tx, WriteHeader, n);

                _spi.Write(tx);

                address += n; offset += n; count -= n;
            }
        }

        // Next payload length: bounded by the packet size and never crossing a 1 KB page
        private int Next(int address, int count)
        {
            int n = count < _payload ? count : _payload;
            int room = PageSize - (address & (PageSize - 1));
            return n < room ? n : room;
        }

        private void Check(int address, byte[] buffer, int offset, int count)
        {
            if (_spi == null) throw new InvalidOperationException();
            if (buffer == null) throw new ArgumentNullException();
            if (address < 0 || count < 0 || address > Size - count) throw new ArgumentOutOfRangeException();
            if (offset < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException();
        }
    }
}
