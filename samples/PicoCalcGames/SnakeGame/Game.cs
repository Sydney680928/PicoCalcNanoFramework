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
using PicoCalcNano;
using System;
using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace SnakeGame
{
    public class Game : IGame
    {
        private const int _pixelWidth = 10;
        private const int _pixelHeight = 10;

        private const byte EMPTY = 0x00;
        private const byte WALL = 0x01;
        private const byte PRIZE = 0x02;
        private const byte SNAKE = 0xFF;

        private const string SERPENTIN_MELODY = "D4:120 E4:120 F4:120 E4:120 D4:120 F4:120 A4:240 R:60 G4:120 A4:120 Bb4:120 A4:120 G4:120 Bb4:120 D5:240 R:60 C#5:120 A4:120 E5:120 C#5:120 D5:360 S:440>880:400";
        private const string TARGET_MELODY = "D4:90 F#4:90 A4:90 D5:90 R:40 A4:90 D5:90 F#5:90 R:40 D5:120 F#5:120 S:500>740:120 F#5:450";
        private const string WAKA_EFFECT = "S:250>650:65 S:650>250:65";

        private bool _stopRun;
        private bool _gameOver;
        private int _width;
        private int _height;
        private PicoCalcDisplay _display;
        private PicoCalcKeyboard _keyboard;
        private PicoCalcSound _sound;
        private int _xPos;
        private int _yPos;
        private int _xDirection;
        private int _yDirection;
        private readonly Queue _body = new Queue();
        private readonly byte[] _occupied;
        private int _shift = 0;
        private int _score = 0;
        private bool _prize;
        private int _health;
        private int _lastHealth;
        private char _lastKey = '\0';
        private bool _stopRunRequested;
        private PicoCalcCanvas _snakeSprite;
        private PicoCalcCanvas _foodSprite;
        private PicoCalcCanvas _wallSprite;
        private Timer _healthTimer;
        private int _target;
        private int _level;
        private Random _random = new();
        private ArrayList _levels = new();
        private GameLevel _gameLevel;
        private bool _exitRequested;

        public Game()
        {
            _width = 320 / _pixelWidth;
            _height = 320 / _pixelHeight;

            _occupied = new byte[_width * _height];

            var snakePattern = new string[]
            {
                "..........",
                "..******..",
                ".********.",
                ".********.",
                ".********.",
                ".********.",
                ".********.",
                ".********.",              
                "..******..",      
                ".........."
            };

            _snakeSprite = MakeSprite(snakePattern, PicoCalcColors.Green);

            var headUpPattern = new string[]
            {
                "...*..*...",
                "....**....",
                "....**....",
                "...****...",
                ".********.",
                ".********.",
                ".********.",
                ".********.",
                "..******..",
                ".........."                    
            };

            var foodPattern = new string[]
            {
                "......*...",
                ".....*....",
                "..**.*.**.",
                "**********",
                "**********",
                "**********",
                "**********",
                ".********.",
                ".********.",
                "..******.."
            };

            _foodSprite = MakeSprite(foodPattern, PicoCalcColors.Yellow);

            var wallPattern = new string[]
            {
                "*.*.*.*.*.",
                ".*.*.*.*.*",
                "*.*.*.*.*.",
                ".*.*.*.*.*",
                "*.*.*.*.*.",
                ".*.*.*.*.*",
                "*.*.*.*.*.",
                ".*.*.*.*.*",
                "*.*.*.*.*.",
                ".*.*.*.*.*"
            };

            _wallSprite = MakeSprite(wallPattern, PicoCalcColors.Red);

            _healthTimer = new Timer(HealthTimerCallback, null, Timeout.Infinite, Timeout.Infinite);

            _levels.Add(new GameLevel(10, 5, 5000, 3, 5));
            _levels.Add(new GameLevel(15, 5, 4500, 5, 5));
            _levels.Add(new GameLevel(20, 8, 4000, 5, 5));
            _levels.Add(new GameLevel(25, 8, 3500, 8, 15));
            _levels.Add(new GameLevel(30, 10, 3000, 8, 15));
            _levels.Add(new GameLevel(35, 10, 2500, 8, 15));
            _levels.Add(new GameLevel(40, 10, 2000, 10, 35));
            _levels.Add(new GameLevel(45, 15, 1500, 10, 35));
            _levels.Add(new GameLevel(50, 20, 1000, 10, 55));
            _levels.Add(new GameLevel(55, 30, 1000, 10, 75));
        }

        public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
        {
            _display = display;
            _keyboard = keyboard;
            _sound = sound;

            _display.FillScreen(PicoCalcColors.Black);

            _display.FillRect(0, 0, 10, 320, PicoCalcColors.Blue);
            _display.FillRect(310, 0, 10, 320, PicoCalcColors.Blue);
            _display.FillRect(0, 0, 320, 20, PicoCalcColors.Blue);
            _display.FillRect(0, 310, 320, 10, PicoCalcColors.Blue);

            _keyboard.KeyDown += Keyboard_KeyDown;

            while (!_stopRun)
            {
                _level = 1;
                _score = 0;

                InitLevel(_level);

                while (!_gameOver)
                {
                    if (_stopRunRequested)
                    {
                        Cleanup();
                        return;
                    }

                    if (_health != _lastHealth)
                        DrawHealth();

                    if (!_prize)
                    {
                        int x = 0;
                        int y = 0;

                        while (true)
                        {
                            x = _random.Next(_width - 1);
                            y = _random.Next(_height - 1);

                            if (x < 1 || y < 2)
                                continue;

                            if (_occupied[y * _width + x] == EMPTY)
                            {
                                _prize = true;
                                _occupied[y * _width + x] = PRIZE;
                                DrawFood(x, y);
                                break;
                            }
                        }
                    }

                    if (_shift > 0)
                        _shift--;

                    if (!Move(_xPos, _yPos, _shift > 0))
                    {
                        _healthTimer.Change(Timeout.Infinite, Timeout.Infinite);

                        if (_exitRequested)
                        {
                            Cleanup();
                            return;
                        }

                        _sound.PlayEffectAsync(PicoCalcEffect.Fall);

                        _gameOver = true;
                        _stopRun = !ShowGameOverAndWaitForNewGame();
                    }
                    else
                    {
                        Thread.Sleep(150);

                        _xPos += _xDirection;
                        _yPos += _yDirection;
                    }
                }

                _healthTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }

            Cleanup();
        }

        private void InitLevel(int level)
        {
            _healthTimer.Change(Timeout.Infinite, Timeout.Infinite);

            _display.FillRect(11, 20, 320 - 10 * 2, 320 - 30, PicoCalcColors.Black);

            ShowMessage($"LEVEL {level}", PicoCalcColors.White, PicoCalcColors.Red);

            _sound.Play(SERPENTIN_MELODY);

            HideMessage();

            _gameLevel = (GameLevel)_levels[level - 1];  

            int x = 0;
            int y = 0;

            _gameOver = false;
            _prize = false;

            _body.Clear();

            _xPos = 10;
            _yPos = 10;

            _xDirection = 1;
            _yDirection = 0;

            _target = _gameLevel.Target;

            for (int i = 0; i < _occupied.Length; i++)
                _occupied[i] = EMPTY;

            for (int i = 0; i < _gameLevel.Walls; i++)
            {
                do
                {
                    x = _random.Next(_width - 1);
                    y = _random.Next(_height - 1);

                } while (x <= 1 || y <= 2 || (x > _xPos - 4 && x < _xPos + 4) || (y > _yPos - 4 && y < _yPos + 4));

                _occupied[y * _width + x] = WALL;

                DrawWall(x, y);
            }

            DrawInformations();

            _shift = _gameLevel.Shift;

            _health = 10;
            _lastHealth = 0;
            _healthTimer.Change(_gameLevel.HealthSpeed, _gameLevel.HealthSpeed);

            DrawHealth();
        }

        private bool ShowGameOverAndWaitForNewGame()
        {
            ShowMessage("GAME OVER !", PicoCalcColors.White, PicoCalcColors.Red);
            Thread.Sleep(2000);

            ShowMessage("NEW GAME (Y/N) ?", PicoCalcColors.White, PicoCalcColors.Red);

            while (true)
            {
                _lastKey = '\0';

                while (_lastKey != 'y' && _lastKey != 'n')
                    Thread.Sleep(250);

                return _lastKey == 'y';              
            }
        }

        private void ShowMessage(string message, int messageColor, int backColor)
        {
            var size = PicoCalcDisplay.MeasureText(message, 1);
            
            _display.FillRect(50, 130, 320 - 100, 40, backColor);
            _display.DrawText((320 - size) / 2, 140, message, messageColor, backColor, 1);
        }

        private void HideMessage()
        {
            _display.FillRect(50, 130, 320 - 100, 40, PicoCalcColors.Black);
        }

        private void Keyboard_KeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            _lastKey = e.Char;

            if (!_gameOver)
            {
                switch (e.Code)
                {
                    case PicoCalcKeys.Up:
                        _xDirection = 0;
                        _yDirection = -1;
                        break;

                    case PicoCalcKeys.Down:
                        _xDirection = 0;
                        _yDirection = 1;
                        break;

                    case PicoCalcKeys.Left:
                        _xDirection = -1;
                        _yDirection = 0;
                        break;

                    case PicoCalcKeys.Right:
                        _xDirection = 1;
                        _yDirection = 0;
                        break;

                    case PicoCalcKeys.Esc:
                        _stopRunRequested = !_stopRunRequested;
                        break;
                }
            }
        }

        private void DrawSnake(int x, int y, bool visible)
        {
            x *= _pixelWidth;
            y *= _pixelHeight;

            if (visible)
            {
                _snakeSprite.DrawTo(_display, x, y);
            }
            else
            {
                _display.FillRect(x, y, _pixelWidth, _pixelHeight, PicoCalcColors.Black);
            }
        }

        private void DrawWall(int x, int y)
        {
            x *= _pixelWidth;
            y *= _pixelHeight;

            _wallSprite.DrawTo(_display, x, y);
        }

        private void DrawFood(int x, int y)
        {
            x *= _pixelWidth;
            y *= _pixelHeight;

            _foodSprite.DrawTo(_display, x, y); 
        }

        private void DrawHealth()
        {
            _lastHealth = _health;

            _display.FillRect(260, 6, 50, 10, PicoCalcColors.Red);

            if (_health > 0)
                _display.FillRect(260, 6, _health * 5,10, PicoCalcColors.Green);
        }

        public bool Move(int x, int y, bool grow)
        {
            if (_health == 0)
                return false;

            if (_xPos < 1 || _xPos >= _width - 1 || _yPos < 2 || _yPos >= _height - 1)
                return false;

            SnakeItem p = null;

            if (!grow)
            {
                p = (SnakeItem)_body.Dequeue();
                _occupied[p.Y * _width + p.X] = EMPTY;
                DrawSnake(p.X, p.Y, false);
            }

            int index = y * _width + x;

            if (_occupied[index] == PRIZE)
            {            
                _target--;
                DrawInformations();

                if (_target == 0)
                {
                    _sound.Play(TARGET_MELODY);
                    Thread.Sleep(250);

                    _level++;

                    if (_level > _levels.Count)
                    {
                        _healthTimer.Change(Timeout.Infinite, Timeout.Infinite);

                        ShowMessage("ALL LEVELS ARE COMPLETED !", PicoCalcColors.White, PicoCalcColors.Red);
                        _sound.Play(SERPENTIN_MELODY);

                        ShowMessage("PRESS ANY KEY TO EXIT GAME", PicoCalcColors.White, PicoCalcColors.Red);

                        _lastKey = '\0';

                        while (_lastKey == '\0')
                            Thread.Sleep(250);

                        _exitRequested = true;    
                        return false;
                    }
                    else
                    {
                        InitLevel(_level);
                        return true;
                    }
                }
                else
                {
                    _sound.Play(WAKA_EFFECT);

                    _shift = _gameLevel.Shift;

                    _score += _gameLevel.FoodValue;
                    DrawInformations();

                    _health = 10;                 
                    DrawHealth();

                    _prize = false;
                }
            }
            else if (_occupied[index] != EMPTY)
            {
                return false;
            }

            if (p == null)
            {
                p = new SnakeItem(x, y);
            }
            else
            {
                p.X = x;
                p.Y = y;
            }

            _occupied[index] = SNAKE;
            _body.Enqueue(p);

            DrawSnake(x, y, true);

            return true;
        }

        private void DrawInformations()
        {
            var s = _score.ToString("D5");
            var l = _level.ToString("D2");
            var t = _target.ToString("D2");

            _display.DrawText(10, 2, $"Score:{s} Level:{l} Target:{t}", PicoCalcColors.White, PicoCalcColors.Blue, 1);
        }

        private PicoCalcCanvas MakeSprite(string[] pattern, int color)
        {
            var sprite = new PicoCalcCanvas(_pixelWidth, _pixelHeight);
            sprite.Clear(PicoCalcColors.Black);

            for (int y = 0; y < _pixelHeight; y++)
            {
                string row = pattern[y];

                for (int x = 0; x < _pixelWidth; x++)
                {
                    if (row[x] == '*') 
                        sprite.SetPixel(x, y, color);
                }
            }

            return sprite;
        }

        private void HealthTimerCallback(object state)
        {
            _health--;

            if (_health < 0)
                _health = 0;

            if (_health < 4)
                _sound.PlayEffect(PicoCalcEffect.Tick);
        }

        private void Cleanup()
        {
            _healthTimer.Dispose();
            _keyboard.KeyDown -= Keyboard_KeyDown;
        }
    }
}
