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

using GameInterfaces;
using nanoFramework.Runtime.Native;
using PicoCalcNano;
using System.Threading;

namespace PicoCalcGames
{
    public class Program
    {
        private static string[] _games;
        private static PicoCalcDisplay _display;
        private static PicoCalcKeyboard _keyboard;
        private static PicoCalcSound _sound;

        public static void Main()
        {
            try
            {
                Pico32Board.Configure();

                _display = new PicoCalcDisplay();
                _display.Init();

                _keyboard = new PicoCalcKeyboard(1, 0x1F);
                _keyboard.Start();

                _sound = new PicoCalcSound();
                _sound.Speaker = PicoCalcSpeaker.Both;

                _games = new string[]
                {   "Snake",
                "Pong",
                "SkyDrop",
                "MoonDrop",
                "Echo",
                "Gloup",
                };

                while (true)
                {
                    _display.FillScreen(PicoCalcColors.Black);

                    IGame game = null;

                    _display.DrawText(10, 5, "PicoCalc", PicoCalcColors.White, PicoCalcColors.Black, 2);
                    _display.DrawText(10, 40, "Small Games", PicoCalcColors.White, PicoCalcColors.Black, 2);

                    _display.DrawText(10, 300, "ESC : EXIT", PicoCalcColors.White, PicoCalcColors.Black, 1);
                    _display.DrawText(320 - 190, 300, "(c) Stéphane Sibué 2026", PicoCalcColors.White, PicoCalcColors.Black, 1);

                    var selectedGame = ShowGamesMenu(_display, _keyboard);

                    switch (selectedGame)
                    {
                        case "Snake":
                            game = new SnakeGame.Game();
                            break;

                        case "Pong":
                            game = new PongGame.Game();
                            break;

                        case "SkyDrop":
                            game = new SkyDropGame.Game();
                            break;

                        case "MoonDrop":
                            game = new MoonDropGame.Game();
                            break;

                        case "Echo":
                            game = new EchoGame.Game();
                            break;

                        case "Gloup":
                            game = new GloupGame.Game();
                            break;

                        case "ESC":
                            break;
                    }

                    if (game != null)
                        game.Run(_display, _keyboard, _sound);

                    if (selectedGame == "ESC")
                        break;
                }

                _display.FillScreen(PicoCalcColors.Black);
                _display.DrawText(10, 5, "Bye...", PicoCalcColors.White, PicoCalcColors.Black, 1);

                Thread.Sleep(1000);
            }
            finally
            {
                _display.HoldChipSelect = false;

                if (_keyboard != null)
                {
                    _keyboard.Stop();
                    _keyboard.Dispose();
                }

                _display.Dispose();
            }
        }

        private static string ShowGamesMenu(PicoCalcDisplay display, PicoCalcKeyboard keyboard)
        {
            int selectedIndex = 0;

            for (int i = 0; i < _games.Length; i++)
                DrawMenuItem(i, i == selectedIndex);

            var exitMenu = false;

            _keyboard.KeyDown += Keyboard_KeyDown;

            while (!exitMenu)
                Thread.Sleep(250);

            _keyboard.KeyDown -= Keyboard_KeyDown;

            if (selectedIndex == -1)
                return "ESC";

            return _games[selectedIndex];

            void Keyboard_KeyDown(object sender, PicoCalcKeyEventArgs e)
            {
                switch (e.Code)
                {
                    case PicoCalcKeys.Up:
                        if (selectedIndex > 0)
                        {
                            DrawMenuItem(selectedIndex, false);
                            selectedIndex--;
                            DrawMenuItem(selectedIndex, true);
                        }
                        break;

                    case PicoCalcKeys.Down:
                        if (selectedIndex < _games.Length - 1)
                        {
                            DrawMenuItem(selectedIndex, false);
                            selectedIndex++;
                            DrawMenuItem(selectedIndex, true);
                        }
                        break;

                    case PicoCalcKeys.Enter:
                        exitMenu = true;
                        break;

                        case PicoCalcKeys.Esc:
                        selectedIndex = -1;
                        exitMenu = true;
                        break;
                }
            }
        }

        private static void DrawMenuItem(int index, bool selected)
        {
            if (index > -1 && index < _games.Length)
            {
                int backgroundColor = selected ? PicoCalcColors.White : PicoCalcColors.Black;
                int foregroundColor = selected ? PicoCalcColors.Black : PicoCalcColors.White;

                int y = 100 + index * 30;

                _display.FillRect(10, y, 320 - 20, 30, backgroundColor);
                _display.DrawText(20, y + 5, _games[index], foregroundColor, backgroundColor, 1);

            }
        }
    }
}
