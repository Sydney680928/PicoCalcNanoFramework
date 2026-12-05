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

// SkyDrop - catch the jumpers with your boat before they fall into the sea.
//
// Controls: Left / Right arrows move the boat, A / B start game A or B,
// Enter starts / replays the last mode, Esc quits,
// F1 shows all the drawings at once (and returns to the game).
// 3 misses and the game is over.

using System.Diagnostics;
using System.Threading;
using GameInterfaces;
using PicoCalcNano;

namespace SkyDropGame
{
    public class Game : IGame
    {
        // ---- Layout (pixels) ----
        private const int HeaderHeight = 20;
        private const int SeaTop = 296;
        private const int CellSize = 24;
        private const int FirstCellY = 68;       // just under the helicopter
        private const int LastCellY = 250;
        private const int BoatY = 274;
        private const int BoatWidth = 48;
        private const int BoatHeight = 22;
        private const int SharkY = 300;
        private const int SharkWidth = 40;
        private const int SharkHeight = 16;

        private const int SwimmerY = 298;
        private const int SwimmerWidth = 32;
        private const int SwimmerHeight = 22;
        private const int RescueMs = 600;        // how long the rescued jumper stays visible
        private const int SharkStep = 8;         // pixels per animation frame

        private const int HelicopterX = 204;
        private const int HelicopterY = 28;
        private const int RotorX = HelicopterX + 40;    // center of the main rotor
        private const int RotorY = HelicopterY + 2;
        private const int RotorHalfWidth = 32;
        private const int RotorFrameMs = 60;

        // Jumper hanging in the palm tree (game B), under its lowest leaf
        private const int HungX = 66;
        private const int HungY = 180;
        private const int HungWidth = 32;
        private const int SwingFrameMs = 180;

        // Shark fins showing the misses, on the right of the screen
        private const int FinX = 280;
        private const int FinY = 140;
        private const int FinWidth = 40;
        private const int FinHeight = 24;
        private const int FinStep = 30;

        // Left of the first position of each lane: side by side under the helicopter door
        private static readonly int[] JumpX = { 200, 226, 252 };

        // Center of the boat for each lane
        private static readonly int[] LaneX = { 60, 160, 260 };

        // ---- Colors ----
        private const int SkyColor = 0x80C0FF;
        private const int SeaColor = 0x30B8C8;
        private const int HeaderColor = PicoCalcColors.Black;

        // ---- Sounds ----
        private const string StepSound = "D4:15";
        private const string CatchSound = "F#4:50 A4:50 D5:90";
        private const string OverSound = "SF:500>100:600";
        private const string BonusSound = "D4:90 F#4:90 A4:90 D5:180 R:60 B4:90 D5:90 F#5:300";
        private const string SplashSound = "SF:400>150:300";
        private const string ChompSound = "D4:60 R:40 D4:60";

        private readonly SkyDropEngine _engine = new SkyDropEngine();
        private readonly bool[][] _shown = new bool[SkyDropEngine.LaneCount][];
        private int _shownBoat;
        private bool _shownHung;
        private readonly PicoCalcCanvas[] _hung = new PicoCalcCanvas[3];       // left, middle, right
        private static readonly int[] SwingFrames = { 1, 2, 1, 0 };
        private readonly Stopwatch _swingWatch = Stopwatch.StartNew();
        private int _swingFrame;
        private PicoCalcCanvas _sharkFin;
        private readonly Stopwatch _rotorWatch = Stopwatch.StartNew();
        private int _rotorFrame;
        // Half width of the visible blades for each frame: the rotor seems to turn.
        private static readonly int[] RotorFrames = { 32, 22, 10, 22 };

        private Thread _soundThread;
        private AutoResetEvent _soundSignal;
        private readonly object _soundLock = new object();
        private string _pendingSound;
        private bool _soundRunning;

        private PicoCalcDisplay _display;
        private PicoCalcSound _sound;
        private PicoCalcCanvas _jumper;
        private PicoCalcCanvas _boat;
        private PicoCalcCanvas _boatWithGuest;
        private readonly Stopwatch _rescueWatch = Stopwatch.StartNew();
        private bool _rescued;
        private PicoCalcCanvas _shark;           // swims to the left
        private PicoCalcCanvas _sharkRight;
        private PicoCalcCanvas _faller;
        private PicoCalcCanvas _swimmer;

        // Written by the keyboard thread, read by the game loop
        private bool _enter;
        private bool _gameB;                    // mode chosen for the next game
        private bool _quit;
        private bool _playing;
        private bool _showAll;
        private bool _started;

        public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
        {
            _display = display;
            _sound = sound;
            _quit = false;
            _playing = false;
            _showAll = false;
            _started = false;

            _jumper = Sprites.Make(Sprites.Jumper, SkyColor);
            _boat = Sprites.Make(Sprites.Boat, SkyColor);
            _boatWithGuest = Sprites.Make(Sprites.BoatWithGuest, SkyColor);
            _shark = Sprites.Make(Sprites.Shark, SeaColor);
            _sharkRight = Sprites.Make(Sprites.Shark, SeaColor, true);
            _sharkFin = Sprites.Make(Sprites.SharkFin, SkyColor);
            for (int i = 0; i < _hung.Length; i++)
                _hung[i] = Sprites.MakeSwinging(Sprites.Jumper, SkyColor, (i - 1) * 2);

            _faller = Sprites.Make(Sprites.Faller, SkyColor);
            _swimmer = Sprites.Make(Sprites.Swimmer, SeaColor);

            for (int i = 0; i < SkyDropEngine.LaneCount; i++)
                _shown[i] = new bool[_engine.Cells[i].Length];

            keyboard.KeyDown += OnKeyDown;
            StartSoundWorker();

            try
            {
                DrawScene();
                DrawTitle();

                while (WaitEnter())
                {
                    PlayGame();
                }
            }
            finally
            {
                keyboard.KeyDown -= OnKeyDown;
                StopSoundWorker();
                display.FillScreen(PicoCalcColors.Black);
            }
        }

        // ---- Sound: played by a dedicated thread, so that the game never waits for a note ----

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
                    _sound.Play(melody);
            }
        }

        private void PlayGame()
        {
            _engine.GameB = _gameB;
            _engine.Reset();
            DrawScene();
            DrawHeader();
            DrawBoat();

            var watch = Stopwatch.StartNew();
            _playing = true;
            _started = true;

            while (!_quit && !_engine.IsOver)
            {
                if (_showAll)
                {
                    _playing = false;
                    ShowAllDrawings();
                    _playing = true;
                    watch.Restart();
                }

                if (_rescued && _rescueWatch.ElapsedMilliseconds >= RescueMs)
                {
                    _rescued = false;
                    DrawBoat();
                }

                if (_engine.Boat != _shownBoat)
                    DrawBoat();

                if (watch.ElapsedMilliseconds >= _engine.TickDelay)
                {
                    watch.Restart();

                    GameEvent result = _engine.Tick();
                    DrawJumpers();

                    switch (result)
                    {
                        case GameEvent.Step:
                            PlaySound(StepSound);
                            break;

                        case GameEvent.Catch:
                            DrawHeader();
                            _rescued = true;
                            DrawBoat();
                            PlaySound(CatchSound);
                            _rescueWatch.Restart();
                            break;

                        case GameEvent.Bonus:
                            DrawHeader();
                            _rescued = true;
                            DrawBoat();
                            PlaySound(BonusSound);
                            _rescueWatch.Restart();
                            break;

                        case GameEvent.Miss:
                        case GameEvent.GameOver:
                            DrawHeader();
                            AnimateMiss(_engine.LastLane);

                            if (result == GameEvent.GameOver)
                                PlaySound(OverSound);

                            watch.Restart();
                            break;
                    }
                }

                AnimateRotor();
                Thread.Sleep(10);
            }

            _playing = false;

            if (!_quit)
                DrawGameOver();
        }

        // Sky, sea and an empty "LCD": nothing is lit.
        private void DrawScene()
        {
            _display.FillRect(0, 0, PicoCalcDisplay.Width, HeaderHeight, HeaderColor);
            _display.FillRect(0, HeaderHeight, PicoCalcDisplay.Width, SeaTop - HeaderHeight, SkyColor);
            _display.FillRect(0, SeaTop, PicoCalcDisplay.Width, PicoCalcDisplay.Height - SeaTop, SeaColor);

            for (int lane = 0; lane < SkyDropEngine.LaneCount; lane++)
                for (int i = 0; i < _shown[lane].Length; i++)
                    _shown[lane][i] = false;

            _shownBoat = -1;
            _rescued = false;
            _shownHung = false;

            DrawDecor();
        }

        // Static scenery, placed outside the jumpers' positions.
        private void DrawDecor()
        {
            var cloud = Sprites.MakeCloud(SkyColor);
            cloud.DrawTo(_display, 16, 34);
            cloud.DrawTo(_display, 104, 56);
            cloud.DrawTo(_display, 16, 90);

            Sprites.MakeHelicopter(SkyColor).DrawTo(_display, HelicopterX, HelicopterY);
            // The tree leans towards the left lane: it is sent in three slices, so that its
            // rectangles never cover a jumper's or the boat's position.
            DrawIslandSlice(140, 86, 76);
            DrawIslandSlice(216, 74, 34);
            DrawIslandSlice(250, 46, 24);
            DrawIslandSlice(274, 36, SeaTop - 274);
        }

        private void DrawHeader()
        {
            string text = "SCORE " + _engine.Score.ToString("D4") + (_engine.GameB ? "        GAME B" : "        GAME A");
            _display.DrawText(10, 2, text, PicoCalcColors.White, HeaderColor, 1);
            DrawMisses();
        }

        private void DrawIslandSlice(int y, int width, int height)
        {
            Sprites.MakeIsland(SkyColor, y, width, height).DrawTo(_display, 0, y);
        }

        private void DrawMisses()
        {
            for (int i = 0; i < SkyDropEngine.MaxMisses; i++)
            {
                if (i < _engine.Misses)
                    _sharkFin.DrawTo(_display, FinX, FinY + i * FinStep);
                else
                    _display.FillRect(FinX, FinY + i * FinStep, FinWidth, FinHeight, SkyColor);
            }
        }

        // Only the cells that changed are sent to the screen.
        private void DrawJumpers()
        {
            if (_engine.Hung != _shownHung)
            {
                _shownHung = _engine.Hung;

                if (_shownHung)
                    DrawHung();
                else
                    _display.FillRect(HungX, HungY, HungWidth, CellSize, SkyColor);
            }

            for (int lane = 0; lane < SkyDropEngine.LaneCount; lane++)
            {
                bool[] cells = _engine.Cells[lane];
                int last = cells.Length - 1;

                for (int i = 0; i <= last; i++)
                {
                    if (cells[i] == _shown[lane][i])
                        continue;

                    _shown[lane][i] = cells[i];

                    int x = CellX(lane, i);
                    int y = CellY(lane, i);

                    if (cells[i])
                        _jumper.DrawTo(_display, x, y);
                    else
                        _display.FillRect(x, y, CellSize, CellSize, SkyColor);
                }
            }
        }

        private void DrawBoat()
        {
            int boat = _engine.Boat;

            if (_shownBoat >= 0)
                _display.FillRect(LaneX[_shownBoat] - BoatWidth / 2, BoatY, BoatWidth, BoatHeight, SkyColor);

            var picture = _rescued ? _boatWithGuest : _boat;
            picture.DrawTo(_display, LaneX[boat] - BoatWidth / 2, BoatY);
            _shownBoat = boat;
        }

        // The jumper falls into the sea, then the shark comes for him.
        private void AnimateMiss(int lane)
        {
            _rescued = false;
            DrawBoat();

            int x = LaneX[lane] - CellSize / 2;
            int fallY = SeaTop - CellSize;

            _faller.DrawTo(_display, x, fallY);
            AnimationPause(200);
            _display.FillRect(x, fallY, CellSize, CellSize, SkyColor);
            DrawBoat();

            int swimmerX = LaneX[lane] - SwimmerWidth / 2;
            _swimmer.DrawTo(_display, swimmerX, SwimmerY);
            PlaySound(SplashSound);
            AnimationPause(300);

            // The shark comes from the farthest side of the screen.
            bool fromLeft = LaneX[lane] > PicoCalcDisplay.Width / 2;
            PicoCalcCanvas shark = fromLeft ? _sharkRight : _shark;

            int sharkX = fromLeft ? 0 : PicoCalcDisplay.Width - SharkWidth;
            int target = LaneX[lane] - SharkWidth / 2;
            int direction = fromLeft ? 1 : -1;

            shark.DrawTo(_display, sharkX, SharkY);

            while (!_quit && sharkX != target)
            {
                int previous = sharkX;
                sharkX += direction * SharkStep;

                if ((target - sharkX) * direction < 0)
                    sharkX = target;

                shark.DrawTo(_display, sharkX, SharkY);

                // Erase only the strip left behind.
                int moved = (sharkX - previous) * direction;
                int stripX = fromLeft ? previous : sharkX + SharkWidth;
                _display.FillRect(stripX, SharkY, moved, SharkHeight, SeaColor);

                AnimationPause(30);
            }

            PlaySound(ChompSound);
            AnimationPause(300);

            _display.FillRect(sharkX, SharkY, SharkWidth, SharkHeight, SeaColor);
            _display.FillRect(swimmerX, SwimmerY, SwimmerWidth, SwimmerHeight, SeaColor);
        }

        // Waits while keeping the boat responsive.
        private void AnimationPause(int milliseconds)
        {
            for (int t = 0; t < milliseconds && !_quit; t += 10)
            {
                if (_engine.Boat != _shownBoat)
                    DrawBoat();

                AnimateRotor();
                Thread.Sleep(10);
            }
        }

        // Redraws only the two lines of the rotor. Called from all the waiting loops.
        private void AnimateRotor()
        {
            AnimateHung();

            if (_rotorWatch.ElapsedMilliseconds < RotorFrameMs)
                return;

            _rotorWatch.Restart();
            _rotorFrame = (_rotorFrame + 1) % RotorFrames.Length;

            int half = RotorFrames[_rotorFrame];
            int side = RotorHalfWidth - half;

            _display.FillRect(RotorX - half, RotorY, half * 2, 2, PicoCalcColors.Black);

            if (side > 0)
            {
                _display.FillRect(RotorX - RotorHalfWidth, RotorY, side, 2, SkyColor);
                _display.FillRect(RotorX + half, RotorY, side, 2, SkyColor);
            }
        }

        private void DrawTitle()
        {
            DrawCentered("SKYDROP", 90, 3);
            DrawCentered("LEFT / RIGHT : MOVE", 160, 1);
            DrawCentered("A : GAME A    B : GAME B", 185, 1);
            DrawCentered("ENTER : PLAY   ESC : QUIT", 210, 1);
        }

        private void DrawGameOver()
        {
            DrawCentered("GAME OVER", 120, 2);
            DrawCentered("ENTER : REPLAY   ESC : QUIT", 180, 1);
            DrawCentered("A : GAME A    B : GAME B", 205, 1);
        }

        // Lights every "LCD segment" until F1 is pressed again, then restores the previous screen.
        private void ShowAllDrawings()
        {
            DrawScene();
            _display.DrawText(10, 2, "ALL DRAWINGS    F1 : BACK", PicoCalcColors.White, HeaderColor, 1);

            for (int lane = 0; lane < SkyDropEngine.LaneCount; lane++)
            {
                int last = _shown[lane].Length - 1;

                for (int i = 0; i <= last; i++)
                    _jumper.DrawTo(_display, CellX(lane, i), CellY(lane, i));

                _boat.DrawTo(_display, LaneX[lane] - BoatWidth / 2, BoatY);
            }

            _boatWithGuest.DrawTo(_display, LaneX[1] - BoatWidth / 2, BoatY);

            _shownHung = true;
            DrawHung();

            for (int i = 0; i < SkyDropEngine.MaxMisses; i++)
                _sharkFin.DrawTo(_display, FinX, FinY + i * FinStep);

            // Drawings of the miss animation, side by side so that they do not overlap.
            _faller.DrawTo(_display, LaneX[1] + 28, SeaTop - CellSize);
            _swimmer.DrawTo(_display, LaneX[0] - SwimmerWidth / 2, SwimmerY);
            _shark.DrawTo(_display, LaneX[0] + 20, SharkY);
            _sharkRight.DrawTo(_display, LaneX[2] - SharkWidth / 2, SharkY);

            while (_showAll && !_quit)
            {
                AnimateRotor();
                Thread.Sleep(20);
            }

            if (_quit)
                return;

            DrawScene();

            if (_started)
            {
                DrawHeader();
                DrawBoat();
                DrawJumpers();

                if (_engine.IsOver)
                    DrawGameOver();
            }
            else
            {
                DrawTitle();
            }
        }

        private int CellX(int lane, int step)
        {
            int endX = LaneX[lane] - CellSize / 2;
            return JumpX[lane] + (endX - JumpX[lane]) * step / (_shown[lane].Length - 1);
        }

        private int CellY(int lane, int step)
        {
            return FirstCellY + (LastCellY - FirstCellY) * step / (_shown[lane].Length - 1);
        }

        // The jumper caught in the palm tree swings. Called with the rotor, from all the waiting loops.
        private void AnimateHung()
        {
            if (!_shownHung || _swingWatch.ElapsedMilliseconds < SwingFrameMs)
                return;

            _swingWatch.Restart();
            _swingFrame = (_swingFrame + 1) % SwingFrames.Length;
            DrawHung();
        }

        private void DrawHung()
        {
            _hung[SwingFrames[_swingFrame]].DrawTo(_display, HungX, HungY);
        }

        private void DrawCentered(string text, int y, int scale)
        {
            int x = (PicoCalcDisplay.Width - PicoCalcDisplay.MeasureText(text, scale)) / 2;
            _display.DrawText(x, y, text, PicoCalcColors.Black, SkyColor, scale);
        }

        // Waits for Enter. Returns false if Esc was pressed.
        private bool WaitEnter()
        {
            _enter = false;

            while (!_enter && !_quit)
            {
                if (_showAll)
                {
                    ShowAllDrawings();
                    _enter = false;
                }

                AnimateRotor();
                Thread.Sleep(20);
            }

            return !_quit;
        }

        // The keyboard thread only changes the state: all the drawing stays in the game loop.
        private void OnKeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            // A and B only matter on the title and game over screens.
            if (!_playing && e.HasChar)
            {
                char c = e.Char;

                if (c == 'a' || c == 'A') { _gameB = false; _enter = true; }
                else if (c == 'b' || c == 'B') { _gameB = true; _enter = true; }
            }

            switch (e.Code)
            {
                case PicoCalcKeys.Left: if (_playing) _engine.MoveLeft(); break;
                case PicoCalcKeys.Right: if (_playing) _engine.MoveRight(); break;
                case PicoCalcKeys.Enter: _enter = true; break;
                case PicoCalcKeys.Esc: _quit = true; break;
                case PicoCalcKeys.F1: if (!e.IsRepeat) _showAll = !_showAll; break;
            }
        }
    }
}
