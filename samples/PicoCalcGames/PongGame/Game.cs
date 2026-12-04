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

// PongGame - a Pong for the PicoCalc (.NET nanoFramework): you (left, cyan) against the CPU (right, yellow).
//
// Controls: Up / Down arrows (or W / S) move your paddle, Enter starts / replays, Esc quits.
// First to 7 points wins. The ball speeds up as the rally goes on, and the bounce angle depends on
// where the ball hits the paddle (edge = steep angle).
//
//
// NuGet packages / references: PicoCalcNano.Display, PicoCalcNano.Keyboard, PicoCalcNano.Sound,
// nanoFramework.System.Diagnostics.Stopwatch, and a reference to the GameInterfaces project.

using System;
using System.Diagnostics;
using System.Threading;
using GameInterfaces;
using PicoCalcNano;

namespace PongGame
{
    public class Game : IGame
    {
        // ---- Layout (pixels). The screen is 320 x 320: a score band on top, then the court. ----
        private const int PlayTop = 40;          // first row of the court
        private const int PlayBottom = 318;      // first row after the court (exclusive)
        private const int PadW = 6;
        private const int PadH = 48;
        private const int PadMargin = 8;
        private const int LeftPadX = PadMargin;
        private const int RightPadX = PicoCalcDisplay.Width - PadMargin - PadW;
        private const int BallSize = 8;
        private const int NetX = PicoCalcDisplay.Width / 2 - 1;

        // ---- Gameplay ----
        private const int PlayerSpeed = 6;       // pixels per frame
        private const int CpuSpeed = 4;          // lower than the player: the CPU can be beaten
        private const int BaseBallSpeed = 4;
        private const int MaxBallSpeed = 8;
        private const int MaxVerticalSpeed = 5;
        private const int WinScore = 7;
        private const int FrameMs = 33;          // about 30 frames per second

        // ---- Colors ----
        private const int BackColor = PicoCalcColors.Black;
        private const int BallColor = PicoCalcColors.White;
        private const int PlayerColor = PicoCalcColors.Cyan;
        private const int CpuColor = PicoCalcColors.Yellow;
        private const int WallColor = 0x808080;
        private const int NetColor = 0x606060;

        // ---- Sounds (kept in the middle of the range: the PicoCalc speakers are shrill above ~800 Hz) ----
        private const string TitleJingle = "D5:70 A4:70 D5:70 F#5:200";
        private const string WallSound = "D4:20";
        private const string PaddleSound = "A4:25";
        private const string PlayerPointSound = "F#4:70 A4:70 D5:150";
        private const string CpuPointSound = "SF:400>150:300";
        private const string WinSound = "D4:90 F#4:90 A4:90 D5:90 R:40 A4:90 D5:90 F#5:90 R:40 D5:120 F#5:120 S:500>740:120 F#5:450";
        private const string LoseSound = "SF:500>100:600";

        private PicoCalcDisplay _display;
        private PicoCalcSound _sound;
        private readonly Random _random = new Random();

        // Written by the keyboard thread, read by the game loop
        private bool _up;
        private bool _down;
        private bool _enter;
        private bool _quit;

        private int _playerY;
        private int _cpuY;
        private int _playerScore;
        private int _cpuScore;
        private int _hits;
        private int _cpuOffset;

        // Sounds are played by one dedicated thread, created once: the game loop only hands over the next melody
        // (no thread creation and no waiting for the previous note, which made the game freeze).
        private Thread _soundThread;
        private AutoResetEvent _soundSignal;
        private readonly object _soundLock = new object();
        private string _pendingSound;
        private bool _soundRunning;

        public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
        {
            _display = display;
            _sound = sound;
            _up = false;
            _down = false;
            _enter = false;
            _quit = false;

            keyboard.KeyDown += OnKeyDown;
            keyboard.KeyUp += OnKeyUp;
            StartSoundWorker();

            try
            {
                if (TitleScreen())
                {
                    while (!_quit)
                    {
                        PlayMatch();
                    }
                }
            }
            finally
            {
                keyboard.KeyDown -= OnKeyDown;
                keyboard.KeyUp -= OnKeyUp;
                StopSoundWorker();
                display.FillScreen(BackColor);
            }
        }

        // ------------------------------------------------------------------ Sound

        private void StartSoundWorker()
        {
            _soundSignal = new AutoResetEvent(false);
            _pendingSound = null;
            _soundRunning = true;
            _soundThread = new Thread(SoundLoop);
            _soundThread.Start();
        }

        private void StopSoundWorker()
        {
            _soundRunning = false;
            _sound.Stop();              // cuts the melody being played, if any
            _soundSignal.Set();         // wakes the worker so that it can end
            _soundThread.Join();
            _soundThread = null;
        }

        // Returns at once. If a sound is still playing, this one starts right after it (only the latest is kept).
        private void PlaySound(string melody)
        {
            lock (_soundLock)
            {
                _pendingSound = melody;
            }

            _soundSignal.Set();
        }

        private void SoundLoop()
        {
            while (_soundRunning)
            {
                _soundSignal.WaitOne();

                string melody;
                lock (_soundLock)
                {
                    melody = _pendingSound;
                    _pendingSound = null;
                }

                if (melody != null && _soundRunning)
                {
                    _sound.Play(melody);
                }
            }
        }

        // ------------------------------------------------------------------ Keyboard

        private void OnKeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            switch (e.Code)
            {
                case PicoCalcKeys.Up: _up = true; break;
                case PicoCalcKeys.Down: _down = true; break;
                case PicoCalcKeys.Enter: _enter = true; break;
                case PicoCalcKeys.Esc: _quit = true; break;
            }

            if (e.HasChar)
            {
                if (e.Char == 'w' || e.Char == 'W') { _up = true; }
                else if (e.Char == 's' || e.Char == 'S') { _down = true; }
            }
        }

        private void OnKeyUp(object sender, PicoCalcKeyEventArgs e)
        {
            switch (e.Code)
            {
                case PicoCalcKeys.Up: _up = false; break;
                case PicoCalcKeys.Down: _down = false; break;
            }

            if (e.HasChar)
            {
                if (e.Char == 'w' || e.Char == 'W') { _up = false; }
                else if (e.Char == 's' || e.Char == 'S') { _down = false; }
            }
        }

        // ------------------------------------------------------------------ Screens

        // Returns false if the player quit.
        private bool TitleScreen()
        {
            _display.FillScreen(BackColor);
            DrawCentered("PONG", 50, PicoCalcColors.White, 5);
            DrawCentered("UP / DOWN : MOVE", 170, PlayerColor, 2);
            DrawCentered("ENTER : PLAY", 200, PicoCalcColors.White, 2);
            DrawCentered("ESC : QUIT", 230, PicoCalcColors.White, 2);
            PlaySound(TitleJingle);

            return WaitEnter();
        }

        private void EndScreen()
        {
            bool win = _playerScore >= WinScore;

            _display.FillRect(40, 110, 240, 100, BackColor);
            _display.DrawRect(40, 110, 240, 100, PicoCalcColors.White);
            DrawCentered(win ? "YOU WIN!" : "CPU WINS", 126, win ? PicoCalcColors.Green : PicoCalcColors.Red, 3);
            DrawCentered("ENTER: REPLAY   ESC: QUIT", 176, PicoCalcColors.White, 1);
            PlaySound(win ? WinSound : LoseSound);
        }

        private void DrawCentered(string text, int y, int color, int scale)
        {
            int x = (PicoCalcDisplay.Width - PicoCalcDisplay.MeasureText(text, scale)) / 2;
            _display.DrawText(x, y, text, color, BackColor, scale);
        }

        // Waits for Enter. Returns false if Esc was pressed.
        private bool WaitEnter()
        {
            _enter = false;
            while (!_enter && !_quit)
            {
                Thread.Sleep(20);
            }

            return !_quit;
        }

        // Sleeps by small steps so that Esc stays responsive.
        private void Pause(int milliseconds)
        {
            for (int t = 0; t < milliseconds && !_quit; t += 20)
            {
                Thread.Sleep(20);
            }
        }

        // ------------------------------------------------------------------ Match

        private void PlayMatch()
        {
            _playerScore = 0;
            _cpuScore = 0;
            _playerY = PlayTop + (PlayBottom - PlayTop - PadH) / 2;
            _cpuY = _playerY;

            DrawCourt();

            int serveDirection = _random.Next(2) == 0 ? 1 : -1;

            while (!_quit && _playerScore < WinScore && _cpuScore < WinScore)
            {
                bool playerScored = PlayPoint(serveDirection);
                if (_quit)
                {
                    return;
                }

                if (playerScored)
                {
                    _playerScore++;
                    PlaySound(PlayerPointSound);
                    serveDirection = 1;     // the loser (the CPU) receives the serve
                }
                else
                {
                    _cpuScore++;
                    PlaySound(CpuPointSound);
                    serveDirection = -1;
                }

                DrawScores();
                Pause(700);
            }

            if (_quit)
            {
                return;
            }

            EndScreen();
            if (WaitEnter())
            {
                return;     // PlayMatch is called again by Run: a new match starts
            }
        }

        // Plays one rally. Returns true if the player scores, false if the CPU does.
        private bool PlayPoint(int direction)
        {
            _hits = 0;
            _cpuOffset = RandomOffset();

            int bx = PicoCalcDisplay.Width / 2 - BallSize / 2;
            int by = (PlayTop + PlayBottom) / 2 - BallSize / 2;
            int vx = BaseBallSpeed * direction;
            int vy = _random.Next(5) - 2;

            _display.FillRect(bx, by, BallSize, BallSize, BallColor);
            Pause(600);

            Stopwatch watch = Stopwatch.StartNew();

            while (!_quit)
            {
                long start = watch.ElapsedTicks;

                MovePlayer();
                MoveCpu(by, vx);

                int nx = bx + vx;
                int ny = by + vy;

                // Top and bottom walls
                if (ny < PlayTop)
                {
                    ny = PlayTop + (PlayTop - ny);
                    vy = -vy;
                    PlaySound(WallSound);
                }
                else if (ny + BallSize > PlayBottom)
                {
                    ny = PlayBottom - BallSize - (ny + BallSize - PlayBottom);
                    vy = -vy;
                    PlaySound(WallSound);
                }

                // Paddles. The test uses the previous and the new position, so a fast ball cannot go through.
                if (vx < 0
                    && bx >= LeftPadX + PadW && nx < LeftPadX + PadW
                    && ny + BallSize > _playerY && ny < _playerY + PadH)
                {
                    nx = LeftPadX + PadW;
                    _hits++;
                    vx = CurrentSpeed();
                    vy = BounceAngle(ny, _playerY);
                    _cpuOffset = RandomOffset();    // the CPU picks a new spot of its paddle to hit with
                    PlaySound(PaddleSound);
                }
                else if (vx > 0
                    && bx + BallSize <= RightPadX && nx + BallSize > RightPadX
                    && ny + BallSize > _cpuY && ny < _cpuY + PadH)
                {
                    nx = RightPadX - BallSize;
                    _hits++;
                    vx = -CurrentSpeed();
                    vy = BounceAngle(ny, _cpuY);
                    PlaySound(PaddleSound);
                }

                // The ball is erased from its old place...
                EraseBall(bx, by);

                // ...and someone scores when it leaves the screen
                if (nx + BallSize <= 0)
                {
                    return false;
                }

                if (nx >= PicoCalcDisplay.Width)
                {
                    return true;
                }

                // ...and drawn at the new one
                bx = nx;
                by = ny;
                _display.FillRect(bx, by, BallSize, BallSize, BallColor);

                // The erasing may have eaten a bit of a paddle when the ball is next to it
                if (bx < LeftPadX + PadW + BallSize || bx + BallSize > RightPadX - BallSize)
                {
                    DrawPaddles();
                }

                // Keep a steady frame rate
                long elapsed = watch.ElapsedTicks - start;
                int sleep = FrameMs - (int)(elapsed * 1000 / Stopwatch.Frequency);
                Thread.Sleep(sleep > 1 ? sleep : 1);
            }

            return false;
        }

        private int CurrentSpeed()
        {
            int speed = BaseBallSpeed + _hits / 3;
            return speed > MaxBallSpeed ? MaxBallSpeed : speed;
        }

        // Vertical speed from the hit position: center of the paddle = straight, edge = steep.
        private int BounceAngle(int ballY, int paddleY)
        {
            int offset = ballY + BallSize / 2 - (paddleY + PadH / 2);
            int half = PadH / 2 + BallSize / 2;
            int vy = offset * MaxVerticalSpeed / half;

            if (vy > MaxVerticalSpeed) { vy = MaxVerticalSpeed; }
            if (vy < -MaxVerticalSpeed) { vy = -MaxVerticalSpeed; }
            return vy;
        }

        private int RandomOffset()
        {
            return _random.Next(PadH - 12) - (PadH - 12) / 2;
        }

        // ------------------------------------------------------------------ Paddles

        private void MovePlayer()
        {
            int move = 0;
            if (_up) { move -= PlayerSpeed; }
            if (_down) { move += PlayerSpeed; }

            if (move != 0)
            {
                int y = ClampPaddle(_playerY + move);
                if (y != _playerY)
                {
                    MovePaddle(LeftPadX, _playerY, y, PlayerColor);
                    _playerY = y;
                }
            }
        }

        // The CPU follows the ball while it comes towards it, and drifts back to the middle otherwise.
        private void MoveCpu(int ballY, int ballSpeedX)
        {
            int targetCenter = ballSpeedX > 0
                ? ballY + BallSize / 2 - _cpuOffset
                : (PlayTop + PlayBottom) / 2;

            int diff = targetCenter - (_cpuY + PadH / 2);
            if (diff > CpuSpeed) { diff = CpuSpeed; }
            else if (diff < -CpuSpeed) { diff = -CpuSpeed; }

            if (diff != 0)
            {
                int y = ClampPaddle(_cpuY + diff);
                if (y != _cpuY)
                {
                    MovePaddle(RightPadX, _cpuY, y, CpuColor);
                    _cpuY = y;
                }
            }
        }

        private static int ClampPaddle(int y)
        {
            if (y < PlayTop) { return PlayTop; }
            if (y > PlayBottom - PadH) { return PlayBottom - PadH; }
            return y;
        }

        // Redraws only what changed: the strip the paddle leaves and the strip it covers.
        private void MovePaddle(int x, int oldY, int newY, int color)
        {
            int d = newY - oldY;

            if (d > 0)
            {
                int h = d < PadH ? d : PadH;
                _display.FillRect(x, oldY, PadW, h, BackColor);
                _display.FillRect(x, newY + PadH - h, PadW, h, color);
            }
            else if (d < 0)
            {
                int h = -d < PadH ? -d : PadH;
                _display.FillRect(x, oldY + PadH - h, PadW, h, BackColor);
                _display.FillRect(x, newY, PadW, h, color);
            }
        }

        private void DrawPaddles()
        {
            _display.FillRect(LeftPadX, _playerY, PadW, PadH, PlayerColor);
            _display.FillRect(RightPadX, _cpuY, PadW, PadH, CpuColor);
        }

        // ------------------------------------------------------------------ Court

        private void DrawCourt()
        {
            _display.FillScreen(BackColor);
            _display.FillRect(0, PlayTop - 2, PicoCalcDisplay.Width, 2, WallColor);
            _display.FillRect(0, PlayBottom, PicoCalcDisplay.Width, PicoCalcDisplay.Height - PlayBottom, WallColor);
            DrawNet(PlayTop, PlayBottom);
            DrawPaddles();
            DrawScores();
        }

        private void DrawScores()
        {
            _display.DrawText(72, 4, _playerScore.ToString(), PlayerColor, BackColor, 2);
            _display.DrawText(232, 4, _cpuScore.ToString(), CpuColor, BackColor, 2);
        }

        // The dotted net, limited to the rows from y0 (included) to y1 (excluded).
        private void DrawNet(int y0, int y1)
        {
            for (int y = PlayTop; y < PlayBottom; y += 16)
            {
                int a = y < y0 ? y0 : y;
                int b = y + 8 > y1 ? y1 : y + 8;
                if (b > a)
                {
                    _display.FillRect(NetX, a, 2, b - a, NetColor);
                }
            }
        }

        private void EraseBall(int x, int y)
        {
            _display.FillRect(x, y, BallSize, BallSize, BackColor);

            // If the ball was crossing the net, put back the part of the net it hid
            if (x < NetX + 2 && x + BallSize > NetX)
            {
                DrawNet(y, y + BallSize);
            }
        }
    }
}
