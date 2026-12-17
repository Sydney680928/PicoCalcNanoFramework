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

using System;
using System.Collections;
using System.Diagnostics;
using System.Threading;
using nanoFramework.Hardware.Esp32;

namespace PicoCalcNano
{
    // Slideshow: the .RAW files of the /Photos folder of the SD card are loaded into the PSRAM, then shown from there.
    // The SD card and the PSRAM share SPI2: the PSRAM driver calls UsePsramPins / UseSdPins when it takes and gives back the bus.
    // Left / Right: previous / next picture. Enter: auto play.
    public class Program
    {
        private const string Folder = "/Photos";
        private const int Width = 320, Height = 320;
        private const int RowBytes = Width * 2;
        private const int BandRows = 16;
        private const int BandBytes = RowBytes * BandRows;
        private const int Bands = Height / BandRows;
        private const int ImageBytes = RowBytes * Height;

        private const int ActionNone = 0, ActionPrevious = 1, ActionNext = 2, ActionAuto = 3;
        private static int _action = ActionNone;

        private static PicoCalcDisplay _display;
        private static PicoCalcPsram _psram;
        private static string _step = "";

        public static void Main()
        {
            ConfigureScreenAndKeyboard();
            UseSdPins();

            _display = new PicoCalcDisplay();
            _display.Init();
            _display.FillScreen(PicoCalcColors.Black);
            _display.DrawText(8, 8, "Photos -> PSRAM", PicoCalcColors.Cyan, PicoCalcColors.Black, 2);

            PsramBlock[] images;
            try
            {
                images = LoadAll();
            }
            catch (Exception e)
            {
                Debug.WriteLine("FAILED at: " + _step);
                Debug.WriteLine(e.GetType().Name + " " + e.Message);
                _display.DrawText(8, 260, "FAILED, see Output", PicoCalcColors.Red, PicoCalcColors.Black, 1);
                Thread.Sleep(Timeout.Infinite);
                return;
            }

            var keyboard = new PicoCalcKeyboard(1, 0x1F);
            keyboard.KeyDown += OnKeyDown;
            keyboard.Start();

            var band = new byte[BandBytes];
            int count = images.Length;
            int current = 0;
            bool auto = false;
            Show(images, current, band);

            while (true)
            {
                int action = _action;
                _action = ActionNone;

                if (action == ActionAuto)
                {
                    auto = !auto;
                }
                else if (action == ActionPrevious)
                {
                    current = (current + count - 1) % count;
                    Show(images, current, band);
                }
                else if (action == ActionNext)
                {
                    current = (current + 1) % count;
                    Show(images, current, band);
                }
                else if (auto)
                {
                    // 1.5 s per picture, while still listening to the keyboard
                    for (int i = 0; i < 75 && _action == ActionNone; i++) Thread.Sleep(20);

                    if (_action == ActionNone)
                    {
                        current = (current + 1) % count;
                        Show(images, current, band);
                    }
                }
                else
                {
                    Thread.Sleep(20);
                }
            }
        }

        private static PsramBlock[] LoadAll()
        {
            _psram = new PicoCalcPsram(UsePsramPins, UseSdPins);

            _step = "PSRAM init";
            if (!_psram.Init()) throw new Exception(_psram.ErrorMessage);

            // Fast is fine here: the pictures can always be reloaded from the SD card
            _psram.Mode = PicoCalcPsramMode.Fast;
            var arena = new PsramArena(_psram);

            // The SD card and the PSRAM share the bus, so a whole picture transits through RAM
            var bands = new byte[Bands][];
            for (int i = 0; i < Bands; i++) bands[i] = new byte[BandBytes];

            string[] files = ListFiles();
            if (files.Length == 0) throw new Exception("No 204800-byte .RAW file in " + Folder);

            var images = new PsramBlock[files.Length];

            for (int n = 0; n < files.Length; n++)
            {
                Status("Photo " + (n + 1) + "/" + files.Length + "  " + files[n] + "   ");
                ReadFromSd(files[n], bands);

                _step = "writing " + files[n] + " to PSRAM";
                images[n] = arena.Alloc(ImageBytes);

                using (_psram.Open())
                {
                    for (int b = 0; b < Bands; b++) images[n].Write(b * BandBytes, bands[b]);
                }
            }

            return images;
        }

        private static string[] ListFiles()
        {
            var sd = new PicoCalcSdCard();
            try
            {
                _step = "SD init";
                if (!sd.Init()) throw new Exception(sd.ErrorMessage);

                _step = "SD mount";
                var fat = new PicoCalcFat(sd);
                if (!fat.Mount()) throw new Exception(fat.ErrorMessage);

                _step = "listing " + Folder;
                PicoCalcFatEntry[] entries = fat.ListDirectory(Folder);
                if (entries == null) throw new Exception(fat.ErrorMessage);

                var found = new ArrayList();
                for (int i = 0; i < entries.Length; i++)
                {
                    PicoCalcFatEntry e = entries[i];
                    if (e.IsDirectory || e.Size != ImageBytes || !e.LongName.ToUpper().EndsWith(".RAW")) continue;
                    if (e.LongName[0] == '.') continue;

                    // sorted by name
                    int at = 0;
                    while (at < found.Count && string.Compare((string)found[at], e.LongName) < 0) at++;
                    found.Insert(at, e.LongName);
                }

                int count = found.Count > 40 ? 40 : found.Count;   // 40 pictures = 8 MB
                var names = new string[count];
                for (int i = 0; i < count; i++) names[i] = (string)found[i];
                return names;
            }
            finally
            {
                sd.Dispose();
            }
        }

        private static void ReadFromSd(string name, byte[][] bands)
        {
            var sd = new PicoCalcSdCard();
            try
            {
                _step = "SD init";
                if (!sd.Init()) throw new Exception(sd.ErrorMessage);

                var fat = new PicoCalcFat(sd);
                if (!fat.Mount()) throw new Exception(fat.ErrorMessage);

                _step = "reading " + name;
                if (!fat.OpenRead(Folder + "/" + name)) throw new Exception(fat.ErrorMessage);

                for (int b = 0; b < bands.Length; b++)
                {
                    int done = 0;
                    while (done < BandBytes)
                    {
                        int got = fat.Read(bands[b], done, BandBytes - done);
                        if (got <= 0) throw new Exception("Incomplete read: " + fat.ErrorMessage);
                        done += got;
                    }
                }

                fat.CloseRead();
            }
            finally
            {
                sd.Dispose();
            }
        }

        private static void Show(PsramBlock[] images, int index, byte[] band)
        {
            long start = DateTime.UtcNow.Ticks;

            using (_psram.Open())
            {
                for (int b = 0; b < Bands; b++)
                {
                    images[index].Read(b * BandBytes, band);
                    _display.WriteRaw(0, b * BandRows, Width, BandRows, band);
                }
            }

            Debug.WriteLine("Photo " + (index + 1) + "/" + images.Length + " shown in " + Ms(start) + " ms");
        }

        private static void Status(string text)
        {
            _display.DrawText(8, 60, text, PicoCalcColors.White, PicoCalcColors.Black, 1);
        }

        private static void OnKeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            if (e.Code == PicoCalcKeys.Left) _action = ActionPrevious;
            else if (e.Code == PicoCalcKeys.Right) _action = ActionNext;
            else if (e.Code == PicoCalcKeys.Enter && !e.IsRepeat) _action = ActionAuto;
        }

        private static long Ms(long since) => (DateTime.UtcNow.Ticks - since) / TimeSpan.TicksPerMillisecond;

        private static void UseSdPins()
        {
            Configuration.SetPinFunction(1, DeviceFunction.SPI2_CLOCK);
            Configuration.SetPinFunction(2, DeviceFunction.SPI2_MOSI);
            Configuration.SetPinFunction(42, DeviceFunction.SPI2_MISO);
            PicoCalcSdCard.SpiBusId = 2;
            PicoCalcSdCard.PinCs = 41;
        }

        private static void UsePsramPins()
        {
            Configuration.SetPinFunction(5, DeviceFunction.SPI2_CLOCK);
            Configuration.SetPinFunction(13, DeviceFunction.SPI2_MOSI);
            Configuration.SetPinFunction(14, DeviceFunction.SPI2_MISO);
        }

        private static void ConfigureScreenAndKeyboard()
        {
            Configuration.SetPinFunction(35, DeviceFunction.SPI1_CLOCK);
            Configuration.SetPinFunction(36, DeviceFunction.SPI1_MOSI);
            Configuration.SetPinFunction(37, DeviceFunction.SPI1_MISO);

            PicoCalcDisplay.SpiBusId = 1;
            PicoCalcDisplay.PinSck = 35;
            PicoCalcDisplay.PinMosi = 36;
            PicoCalcDisplay.PinCs = 38;
            PicoCalcDisplay.PinDc = 39;
            PicoCalcDisplay.PinRst = 40;

            Configuration.SetPinFunction(17, DeviceFunction.I2C1_DATA);
            Configuration.SetPinFunction(18, DeviceFunction.I2C1_CLOCK);
        }
    }
}
