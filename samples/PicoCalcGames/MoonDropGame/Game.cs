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

// MoonDrop - bring the lander gently down on a pad before running out of fuel.
//
// Controls: Left / Right arrows rotate the lander, Up fires the engine (both as long as the key is held),
// Enter starts / goes on, Esc quits.
// A landing needs both feet on a pad, the lander upright and low speeds (H and V are green).
// Narrow pads are worth more. The game ends when the fuel is gone.

using System.Diagnostics;
using System.Threading;
using GameInterfaces;
using PicoCalcNano;

namespace MoonDropGame
{
    public class Game : IGame
    {
        private const int FrameMs = 1000 / MoonDropEngine.FramesPerSecond;
        private const int TurnEvery = 3;            // frames between two steps while Left / Right is held
        private const bool EngineSound = true;      // set to false if it slows the game down

        private const int Ok = PicoCalcColors.Green;
        private const int Alert = PicoCalcColors.Red;
        private const int Text = PicoCalcColors.White;
        private const int Back = PicoCalcColors.Black;

        // ---- Sounds ----
        private const string EngineNoise = "N:40-160:100";
        private const string FuelBeep = "A5:40";
        private const string LandSound = "D4:90 F#4:90 A4:90 D5:250";
        private const string PerfectSound = "D4:90 F#4:90 A4:90 D5:180 R:60 B4:90 D5:90 F#5:300";
        private const string CrashSound = "NF:60-900:700";
        private const string OverSound = "SF:500>100:600";

        private static int _best;                   // best score since the board was started

        private readonly MoonDropEngine _engine = new MoonDropEngine();
        private Graphics _graphics;
        private PicoCalcDisplay _display;
        private PicoCalcSound _sound;

        // Written by the keyboard thread, read by the game loop
        private bool _left;
        private bool _right;
        private bool _up;
        private int _turnTap;                       // a short press must not be lost between two frames
        private bool _upTap;
        private bool _enter;
        private bool _quit;

        // Header: what is on screen
        private readonly string[] _shown = new string[6];

        private Thread _soundThread;
        private AutoResetEvent _soundSignal;
        private readonly object _soundLock = new object();
        private string _pendingSound;
        private bool _soundRunning;
        private bool _soundBusy;

        public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
        {
            _display = display;
            _sound = sound;
            _quit = false;
            _graphics = new Graphics(_engine, display);

            keyboard.KeyDown += OnKeyDown;
            keyboard.KeyUp += OnKeyUp;
            StartSoundWorker();

            try
            {
                _engine.NewGame();
                _graphics.DrawScene();
                DrawTitle();

                while (WaitEnter())
                {
                    PlayGame();
                }
            }
            finally
            {
                keyboard.KeyDown -= OnKeyDown;
                keyboard.KeyUp -= OnKeyUp;
                StopSoundWorker();
                display.FillScreen(Back);
            }
        }

        // One game: attempts until the fuel is gone.
        private void PlayGame()
        {
            _engine.NewGame();

            while (!_quit)
            {
                Fly();

                if (_quit)
                    return;

                if (_engine.State == LanderState.Crashed)
                {
                    PlaySound(CrashSound);
                    _graphics.Explode();
                }
                else
                {
                    PlaySound(_engine.Soft ? PerfectSound : LandSound);
                }

                DrawHeader();

                if (_engine.Score > _best)
                    _best = _engine.Score;

                DrawResult();

                if (_engine.IsOver)
                {
                    Thread.Sleep(800);
                    PlaySound(OverSound);
                    return;                 // the game over screen stays until Enter
                }

                if (!WaitEnter())
                    return;

                _engine.NewAttempt();
            }
        }

        // The flight, until the lander touches the ground.
        private void Fly()
        {
            _graphics.DrawScene();

            for (int i = 0; i < _shown.Length; i++)
                _shown[i] = null;

            _left = false;
            _right = false;
            _up = false;
            _upTap = false;
            _turnTap = 0;

            DrawHeader();
            _graphics.DrawShip();

            var watch = Stopwatch.StartNew();
            int frame = 0;
            int held = 0;

            while (!_quit && _engine.State == LanderState.Flying)
            {
                if (watch.ElapsedMilliseconds < FrameMs)
                {
                    Thread.Sleep(5);
                    continue;
                }

                watch.Restart();
                frame++;

                int turn = _turnTap;
                _turnTap = 0;

                if (turn != 0)
                {
                    held = 0;
                }
                else if (_left != _right && ++held >= TurnEvery)
                {
                    held = 0;
                    turn = _left ? -1 : 1;
                }

                bool thrust = _up || _upTap;
                _upTap = false;

                _engine.Step(thrust, turn);
                _graphics.DrawShip();

                if (frame % 4 == 0)
                    DrawHeader();

                if (EngineSound && _engine.Thrusting && !_soundBusy)
                    PlaySound(EngineNoise);
                else if (_engine.Fuel > 0 && _engine.Fuel < MoonDropEngine.LowFuel && frame % 20 == 0)
                    PlaySound(FuelBeep);
            }
        }

        private void DrawHeader()
        {
            int h = _engine.SpeedH;
            int v = _engine.SpeedV;
            int absH = h < 0 ? -h : h;
            int absV = v < 0 ? -v : v;

            DrawField(0, 0, 0, "SCORE " + _engine.Score.ToString("D5"), Text);
            DrawField(1, 120, 0, "FUEL " + _engine.Fuel.ToString("D4"), _engine.Fuel < MoonDropEngine.LowFuel ? Alert : Text);
            DrawField(2, 248, 0, "LEVEL " + _engine.Level.ToString("D2"), Text);
            DrawField(3, 0, 16, "ALT " + _engine.Altitude.ToString("D3"), Text);
            DrawField(4, 120, 16, "H " + (h < 0 ? "<" : ">") + absH.ToString("D2"),
                absH <= MoonDropEngine.MaxLandingH ? Ok : Alert);
            DrawField(5, 248, 16, "V " + (v < 0 ? "^" : "v") + absV.ToString("D2"),
                v <= MoonDropEngine.MaxLandingV ? Ok : Alert);
        }

        // Only the fields that changed are sent to the screen. The color only depends on the value.
        private void DrawField(int index, int x, int y, string text, int color)
        {
            if (_shown[index] == text)
                return;

            _shown[index] = text;
            _display.DrawGlyphs(x, y, text.ToCharArray(), 0, text.Length, color, Back);
        }

        private void DrawTitle()
        {
            DrawCentered("MOONDROP", 46, 3, Text);
            DrawCentered("LEFT / RIGHT : ROTATE", 108, 1, Text);
            DrawCentered("UP : THRUST", 128, 1, Text);
            DrawCentered("LAND UPRIGHT AND SLOWLY ON A PAD", 156, 1, PicoCalcColors.Yellow);
            DrawCentered("ENTER : PLAY   ESC : QUIT", 182, 1, Text);
        }

        private void DrawResult()
        {
            if (_engine.State == LanderState.Landed)
            {
                DrawCentered(_engine.Soft ? "PERFECT LANDING" : "LANDED", 70, 2, Ok);
                DrawCentered("+" + _engine.Gained + " POINTS", 112, 1, Text);
            }
            else
            {
                DrawCentered("CRASH", 70, 2, Alert);

                string reason = _engine.Reason == CrashReason.OffPad ? "YOU MISSED THE PAD"
                    : _engine.Reason == CrashReason.NotUpright ? "THE LANDER WAS NOT UPRIGHT"
                    : "TOO FAST";
                DrawCentered(reason, 112, 1, Text);
            }

            if (_engine.IsOver)
            {
                DrawCentered("GAME OVER - OUT OF FUEL", 140, 1, Alert);
                DrawCentered("SCORE " + _engine.Score + "   BEST " + _best, 160, 1, Text);
                DrawCentered("ENTER : REPLAY   ESC : QUIT", 184, 1, Text);
            }
            else
            {
                DrawCentered("ENTER : GO ON   ESC : QUIT", 148, 1, Text);
            }
        }

        private void DrawCentered(string text, int y, int scale, int color)
        {
            int x = (PicoCalcDisplay.Width - PicoCalcDisplay.MeasureText(text, scale)) / 2;
            _display.DrawText(x, y, text, color, Back, scale);
        }

        // Waits for Enter. Returns false if Esc was pressed.
        private bool WaitEnter()
        {
            _enter = false;

            while (!_enter && !_quit)
                Thread.Sleep(20);

            return !_quit;
        }

        // The keyboard thread only changes the state: all the drawing stays in the game loop.
        private void OnKeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            switch (e.Code)
            {
                case PicoCalcKeys.Left: _left = true; if (!e.IsRepeat) _turnTap = -1; break;
                case PicoCalcKeys.Right: _right = true; if (!e.IsRepeat) _turnTap = 1; break;
                case PicoCalcKeys.Up: _up = true; _upTap = true; break;
                case PicoCalcKeys.Enter: if (!e.IsRepeat) _enter = true; break;
                case PicoCalcKeys.Esc: _quit = true; break;
            }
        }

        private void OnKeyUp(object sender, PicoCalcKeyEventArgs e)
        {
            switch (e.Code)
            {
                case PicoCalcKeys.Left: _left = false; break;
                case PicoCalcKeys.Right: _right = false; break;
                case PicoCalcKeys.Up: _up = false; break;
            }
        }

        // ---- Sound: played by a dedicated thread, so that the game never waits for a note ----

        private void StartSoundWorker()
        {
            _soundSignal = new AutoResetEvent(false);
            _pendingSound = null;
            _soundBusy = false;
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
                _soundBusy = true;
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
                    _sound.Play(melody);

                lock (_soundLock)
                {
                    _soundBusy = _pendingSound != null;
                }
            }
        }
    }
}
