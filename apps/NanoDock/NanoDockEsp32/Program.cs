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

using NanoBinScan;
using nanoFramework.Runtime.Native;
using PicoCalcNano;
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;

namespace NanoDock
{
    public class Program
    {
        private static ArrayList _applications;
        private static PicoCalcDisplay _display;
        private static PicoCalcKeyboard _keyboard;
        private static PicoCalcSdCard _sdCard;
        private static PicoCalcFat _fat;
        private static Timer _batteryLevelTimer = new Timer(BatteryLevelTimerCallback, null, Timeout.Infinite, Timeout.Infinite);
        private static object _displayLock = new object();  

        public static void Main()
        {
            Pico32Board.Configure();

            InitializeDisplay();

            _display.DrawText(10, 5, "NanoDock", PicoCalcColors.White, PicoCalcColors.Black, 2);
            _display.DrawText(10, 40, ".NET nanoFramework app launcher", PicoCalcColors.White, PicoCalcColors.Black, 1);
            _display.DrawText(320 - 190, 320 - 20, "(c) Stéphane Sibué 2026", PicoCalcColors.White, PicoCalcColors.Black, 1);

            _sdCard = new PicoCalcSdCard();

            if (_sdCard.Init())
            {
                _fat = new PicoCalcFat(_sdCard);

                if (_fat.Mount())
                {
                    BinLoader.LoadStep += BinLoader_LoadStep;

                    _applications = new ArrayList();

                    var entries = _fat.ListDirectory("/NanoDock");

                    if (entries == null)
                    {
                        ShowErrorMessage("NanoDock folder not found !");
                    }
                    else
                    {
                        foreach (var entry in entries)
                        {
                            if (!entry.IsDirectory && entry.LongName.ToUpper().EndsWith(".BIN"))
                                _applications.Add(Path.GetFileNameWithoutExtension(entry.LongName));
                        }

                        if (_applications.Count == 0)
                        {
                            ShowErrorMessage("NanoDock folder is empty !");
                        }
                        else
                        {
                            InitializeKeyboard();

                            DisplayBatteryLevel();

                            _batteryLevelTimer.Change(5000, 5000);

                            var app = SelectAppFromList();

                            _batteryLevelTimer.Dispose();

                            RunApplication(app);

                            InitializeDisplay();

                            ShowMessage("Please wait...");
                            Thread.Sleep(2000);

                            Power.RebootDevice();
                        }
                    }              
                }
                else
                {
                    ShowErrorMessage("Unable to mount SDCard !");
                }
            }
            else
            {
                ShowErrorMessage("Unable to initialize SDCard !");
            }
        }

        private static void BatteryLevelTimerCallback(object state)
        {
            DisplayBatteryLevel();
        }

        private static void DisplayBatteryLevel()
        {
            if (_display != null && _keyboard != null)
            {
                var level = _keyboard.BatteryPercent == -1 ? "___" : _keyboard.BatteryPercent.ToString("D3");   

                lock (_displayLock)
                {
                    _display.DrawText(280, 0, $"{level}%", PicoCalcColors.White, PicoCalcColors.Black, 1);
                }
            }
        }

        private static void BinLoader_LoadStep(string message, int step, int count)
        {
            if (_display != null)
            {
                int w = (int)((double)step / (double)count * 300.0);
                Debug.WriteLine(w.ToString());
                _display.FillRect(10, 170, w, 5, PicoCalcColors.White);    
            }
        }

        private static string SelectAppFromList()
        {
            const int pageSize = 7;

            int selectedIndex = 0;
            int startIndex = 0;

            DrawList(startIndex, pageSize, selectedIndex);  

            var exitMenu = false;

            _keyboard.KeyDown += Keyboard_KeyDown;

            while (!exitMenu)
                Thread.Sleep(250);

            _keyboard.KeyDown -= Keyboard_KeyDown;

            return (string)_applications[selectedIndex];

            void Keyboard_KeyDown(object sender, PicoCalcKeyEventArgs e)
            {
                switch (e.Code)
                {
                    case PicoCalcKeys.Up:
                        if (selectedIndex > 0)
                        {
                            if (selectedIndex == startIndex)
                            {
                                startIndex--;
                                selectedIndex--;
                                DrawList(startIndex, pageSize, selectedIndex);
                            }
                            else
                            {
                                DrawMenuItem(selectedIndex, startIndex, false);
                                selectedIndex--;
                                DrawMenuItem(selectedIndex, startIndex, true);
                            }
                        }
                        break;

                    case PicoCalcKeys.Down:
                        if (selectedIndex < _applications.Count - 1)
                        {
                            if (selectedIndex + 1 >= startIndex + pageSize)
                            {
                                startIndex++;
                                selectedIndex++;
                                DrawList(startIndex, pageSize, selectedIndex);
                            }
                            else 
                            {
                                DrawMenuItem(selectedIndex, startIndex, false);
                                selectedIndex++;
                                DrawMenuItem(selectedIndex, startIndex, true);
                            }
                        }
                        break;

                    case PicoCalcKeys.Enter:
                        exitMenu = true;
                        break;
                }
            }
        }

        private static void DrawList(int startIndex, int pageSize, int selectedIndex)
        {
            _display.FillRect(10, 80, 320 - 20, 320 - 80 - 30, PicoCalcColors.Black);

            for (int i = startIndex; i < _applications.Count && i < (startIndex + pageSize); i++)
                DrawMenuItem(i, startIndex, i == selectedIndex);
        }

        private static void DrawMenuItem(int index, int startIndex, bool selected)
        {
            if (index > -1 && index < _applications.Count)
            {
                int screenIndex = index - startIndex;

                int backgroundColor = selected ? PicoCalcColors.White : PicoCalcColors.Black;
                int foregroundColor = selected ? PicoCalcColors.Black : PicoCalcColors.White;

                int y = 80 + (index - startIndex) * 30;

                lock (_displayLock)
                {
                    _display.FillRect(10, y, 320 - 20, 30, backgroundColor);
                    _display.DrawText(20, y + 5, (string)_applications[index], foregroundColor, backgroundColor, 1);
                }
            }
        }

        private static void ShowMessage(string message, int messageColor, int backColor)
        {
            InitializeDisplay();

            var size = PicoCalcDisplay.MeasureText(message, 1);

            _display.FillRect(10, 130, 320 - 20, 40, backColor);
            _display.DrawText((320 - size) / 2, 140, message, messageColor, backColor, 1);
        }

        private static void ShowMessage(string message) => ShowMessage(message, PicoCalcColors.White, PicoCalcColors.Blue);

        private static void ShowErrorMessage(string message) => ShowMessage(message, PicoCalcColors.White, PicoCalcColors.Red);

        private static bool RunApplication(string binFile)
        {
            bool exitKey = false;

            _display.FillScreen(PicoCalcColors.Black);

            ShowMessage($"Loading {binFile}...");

            MethodInfo main;

            try
            {
                using (var source = new FatBinSource(_fat, $"/NanoDock/{binFile}.bin"))
                {
                    main = BinLoader.Load(source);
                }

                _sdCard.Dispose();
                _sdCard = null;

                _display.Dispose();
                _display = null;

                _keyboard.Dispose();
                _keyboard = null;

                BinLoader.Run(main);

                return true;
            }
            catch (InvalidOperationException ex)
            {
                InitializeDisplay();

                _display.FillScreen(PicoCalcColors.Black);
                _display.DrawText(10, 0, $"Failed to run {binFile} !", PicoCalcColors.Red, PicoCalcColors.Black, 1);

                Debug.WriteLine();
                Debug.WriteLine(ex.Message);

                var lines = ex.Message.Split('\n');
                var y = 30;

                for (int i = 0; i < lines.Length; i++)
                {
                    _display.DrawText(10, y, lines[i], PicoCalcColors.Red, PicoCalcColors.Black, 1);
                    y += 16;
                }

                _display.DrawText(10, 320 - 30, "Press ESC or ENTER to continue", PicoCalcColors.White, PicoCalcColors.Black, 1);

                InitializeKeyboard();

                exitKey = false;
                _keyboard.KeyDown += Keyboard_KeyDown;

                while (!exitKey)
                    Thread.Sleep(250);  

                _keyboard.KeyDown -= Keyboard_KeyDown;
                
                _display.FillScreen(PicoCalcColors.Black);

                return false;
            }
            catch 
            {                 
                ShowErrorMessage($"Failed to load {binFile} !");

                _display.DrawText(10, 320 - 30, "Press ESC or ENTER to continue", PicoCalcColors.White, PicoCalcColors.Black, 1);

                InitializeKeyboard();

                exitKey = false;
                _keyboard.KeyDown += Keyboard_KeyDown;

                while (!exitKey)
                    Thread.Sleep(250);

                _keyboard.KeyDown -= Keyboard_KeyDown;

                _display.FillScreen(PicoCalcColors.Black);

                return false;
            }

            void Keyboard_KeyDown(object sender, PicoCalcKeyEventArgs e)
            {
                if (e.Code == PicoCalcKeys.Esc || e.Code == PicoCalcKeys.Enter)
                    exitKey = true; 
            }
        }

        private static void InitializeDisplay()
        {
            if (_display == null)
            {
                _display = new PicoCalcDisplay();
                _display.Init();
                _display.FillScreen(PicoCalcColors.Black);
            }
        }

        private static void InitializeKeyboard()
        {
            if (_keyboard == null)
            {
                _keyboard = new PicoCalcKeyboard(1, 0x1F);
                _keyboard.Start();
            }
        }
    }
}
