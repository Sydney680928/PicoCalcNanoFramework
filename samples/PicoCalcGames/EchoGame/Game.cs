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

// EchoGame - a memory game for the PicoCalc (.NET nanoFramework).
//
// Four colored pads light up one after the other, each with its own note: watch the sequence, then repeat it with
// the arrow keys. The pads are laid out like the arrow keys (red = Up, green = Left, blue = Right, yellow = Down).
// Each round adds one more step to the sequence, and the sequence gets faster as it grows (after 5 and after 13 steps).
//
// Like the original game, there are four levels: the sequence to repeat is 8, 14, 20 or 31 steps long.
// You have 5 seconds to press each key. One mistake, or a key that comes too late, ends the game: the pad you should
// have pressed then blinks three times, with a beep each time.
//
// The center of the screen always shows the length of the sequence in progress: grey while the computer plays it,
// green when it is your turn. The corners show the level and the best score of the level.
//
// Controls: Up / Left / Right / Down arrows play the pads. On the title screen and between games, Left / Right
// change the level. Enter starts / replays, Esc quits.
//
// NuGet packages / references: PicoCalcNano.Display, PicoCalcNano.Keyboard, PicoCalcNano.Sound,
// nanoFramework.System.Diagnostics.Stopwatch, and a reference to the GameInterfaces project.

using System;
using System.Diagnostics;
using System.Threading;
using GameInterfaces;
using PicoCalcNano;

namespace EchoGame
{
    public class Game : IGame
    {
        // ---- Layout (pixels). The screen is 320 x 320: a 3 x 3 grid of 96 pixel cells. ----
        // The pads are the four cells next to the center, like the arrow keys. The top corners show the level and the
        // best score, the bottom ones the key hints, and the center cell is the status area.
        private const int Cell = 96;
        private const int Origin = (PicoCalcDisplay.Width - 3 * Cell) / 2;     // 16
        private const int PadInset = 4;
        private const int PadSize = Cell - 2 * PadInset;                        // 88
        private const int CenterX = Origin + Cell + Cell / 2;                   // 160
        private const int CenterY = Origin + Cell + Cell / 2;                   // 160, the middle of the left and right pads

        // In the font, digits and capitals use rows 4 to 13 of the 16 rows of a glyph: their middle is at row 9, not 8.
        // So a text is centered on a point by putting the top of its glyphs at (point - 9 * scale).
        private const int GlyphMiddleRow = 9;
        private const int HintY = Origin + 3 * Cell - 22;                       // bottom line of the corners

        // ---- Pads, in this order: Up, Left, Right, Down ----
        private const int PadCount = 4;
        private const int PadUp = 0;
        private const int PadLeft = 1;
        private const int PadRight = 2;
        private const int PadDown = 3;

        private static readonly int[] PadColumn = { 1, 0, 2, 1 };
        private static readonly int[] PadRow = { 0, 1, 1, 2 };

        // Red, green, blue, yellow: bright when lit, dark at rest. Each pad also has a lighter highlight bar near the
        // top edge, which gives it a bit of relief.
        private static readonly int[] BrightColors = { 0xFF2828, 0x28E048, 0x3C64FF, 0xFFE028 };
        private static readonly int[] BrightHighlights = { 0xFF7373, 0x73EB88, 0x809AFF, 0xFFEB73 };
        private static readonly int[] DimColors = { 0x601818, 0x14541E, 0x182A66, 0x625812 };
        private static readonly int[] DimHighlights = { 0x804646, 0x43764B, 0x465585, 0x817941 };

        // Rounded corners (radius 16): the pad is drawn in a canvas with a few horizontal strips, from the top of the pad.
        // Strip number s starts at row StripTop[s], is StripHeight[s] rows high and is StripInset[s] pixels narrower
        // on each side. The straight part of the pad starts at row CornerRows.
        private const int CornerRows = 12;
        private static readonly int[] StripTop = { 0, 1, 2, 3, 4, 5, 6, 7, 9 };
        private static readonly int[] StripHeight = { 1, 1, 1, 1, 1, 1, 1, 2, 3 };
        private static readonly int[] StripInset = { 12, 9, 7, 6, 5, 4, 3, 2, 1 };

        // One note per pad. They are the notes of a G# minor chord, in the middle of the range where the PicoCalc
        // speakers sound best (they are shrill above ~800 Hz and weak below ~250 Hz): blue D#4 < yellow G#4 < red B4
        // < green D#5, the same order as the pitches of the original game.
        private static readonly string[] Notes = { "B4", "D#5", "D#4", "G#4" };

        // ---- Gameplay ----
        private static readonly int[] LevelSteps = { 8, 14, 20, 31 };   // length of the sequence to repeat, per level
        private const int MaxSteps = 31;
        private const int InputTimeoutMs = 5000;        // time allowed to press each key
        private const int TapMs = 250;                  // length of the note when the player taps a pad
        private const int MinLitMs = 150;               // a pad stays lit at least this long...
        private const int MaxLitMs = 350;               // ...and at most this long, even if the key is still down

        // ---- Colors ----
        private const int Back = PicoCalcColors.Black;
        private const int Text = PicoCalcColors.White;
        private const int Label = 0xA0A0A0;

        // ---- Sounds ----
        private const string ErrorBeep = "A4:40";       // a short beep, played with each blink of the pad that was missed
        private const string WinSound = "D#4:90 G#4:90 B4:90 D#5:200 R:40 B4:90 D#5:350";

        // Kept while the board is on
        private static int _level = 1;                  // index in LevelSteps
        private static readonly int[] _best = new int[4];   // best score of each level

        private PicoCalcDisplay _display;
        private PicoCalcSound _sound;
        private PicoCalcCanvas _padCanvas;              // one pad is drawn here, then sent to the screen in one go
        private readonly Random _random = new Random();

        private readonly int[] _sequence = new int[MaxSteps];
        private int _length;
        private int _failedStep;                        // index of the step where the player failed

        // Written by the keyboard thread, read by the game loop
        private readonly bool[] _held = new bool[PadCount];     // pad keys that are down (auto-repeat is ignored)
        private readonly int[] _queue = new int[16];            // pad presses waiting to be read
        private int _queueHead;
        private int _queueTail;
        private readonly object _keyLock = new object();
        private bool _enter;
        private bool _quit;

        // Sounds are played by one dedicated thread, created once: the game loop only hands over the next melody
        // (no thread creation and no waiting for the previous note).
        private Thread _soundThread;
        private AutoResetEvent _soundSignal;
        private readonly object _soundLock = new object();
        private string _pendingSound;
        private bool _soundRunning;

        public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
        {
            _display = display;
            _sound = sound;
            _enter = false;
            _quit = false;

            // The canvas starts black: the corners of the pads are never drawn on, so they stay black
            _padCanvas = new PicoCalcCanvas(PadSize, PadSize);
            _padCanvas.Clear(Back);

            for (int i = 0; i < PadCount; i++)
            {
                _held[i] = false;
            }

            ClearQueue();

            keyboard.KeyDown += OnKeyDown;
            keyboard.KeyUp += OnKeyUp;
            StartSoundWorker();

            try
            {
                TitleScreen();

                while (!_quit)
                {
                    if (!WaitStart())
                    {
                        break;
                    }

                    PlayGame();
                }
            }
            finally
            {
                keyboard.KeyDown -= OnKeyDown;
                keyboard.KeyUp -= OnKeyUp;
                StopSoundWorker();
                _padCanvas = null;
                display.FillScreen(Back);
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

        // The melody string of one note: "G#4:250".
        private static string Note(int pad, int milliseconds)
        {
            return Notes[pad] + ":" + milliseconds.ToString();
        }

        // ------------------------------------------------------------------ Keyboard

        private static int PadOfKey(byte code)
        {
            switch (code)
            {
                case PicoCalcKeys.Up: return PadUp;
                case PicoCalcKeys.Left: return PadLeft;
                case PicoCalcKeys.Right: return PadRight;
                case PicoCalcKeys.Down: return PadDown;
            }

            return -1;
        }

        private void OnKeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            int pad = PadOfKey(e.Code);

            if (pad >= 0)
            {
                // KeyDown is raised again on every auto-repeat: only the first one of a press counts
                if (!_held[pad])
                {
                    _held[pad] = true;
                    Enqueue(pad);
                }

                return;
            }

            switch (e.Code)
            {
                case PicoCalcKeys.Enter: _enter = true; break;
                case PicoCalcKeys.Esc: _quit = true; break;
            }
        }

        private void OnKeyUp(object sender, PicoCalcKeyEventArgs e)
        {
            int pad = PadOfKey(e.Code);

            if (pad >= 0)
            {
                _held[pad] = false;
            }
        }

        private void Enqueue(int pad)
        {
            lock (_keyLock)
            {
                int next = (_queueTail + 1) % _queue.Length;
                if (next != _queueHead)
                {
                    _queue[_queueTail] = pad;
                    _queueTail = next;
                }
            }
        }

        // Returns the oldest pad press, or -1 if there is none.
        private int Dequeue()
        {
            lock (_keyLock)
            {
                if (_queueHead == _queueTail)
                {
                    return -1;
                }

                int pad = _queue[_queueHead];
                _queueHead = (_queueHead + 1) % _queue.Length;
                return pad;
            }
        }

        private void ClearQueue()
        {
            lock (_keyLock)
            {
                _queueHead = 0;
                _queueTail = 0;
            }
        }

        // Waits for a pad key. Returns -1 if Esc was pressed, -2 if nothing was pressed within the time allowed.
        private int WaitPress(int timeoutMs)
        {
            Stopwatch watch = Stopwatch.StartNew();

            while (!_quit)
            {
                int pad = Dequeue();
                if (pad >= 0)
                {
                    return pad;
                }

                if (watch.ElapsedMilliseconds >= timeoutMs)
                {
                    return -2;
                }

                Thread.Sleep(5);
            }

            return -1;
        }

        // Waits for Enter, while Left / Right change the level. Returns false if Esc was pressed.
        private bool WaitStart()
        {
            _enter = false;
            ClearQueue();

            while (!_enter && !_quit)
            {
                int pad = Dequeue();

                if (pad < 0)
                {
                    Thread.Sleep(20);
                }
                else if (pad == PadLeft && _level > 0)
                {
                    _level--;
                    DrawLevel();
                    DrawBest();
                    PlaySound(Note(pad, 60));
                }
                else if (pad == PadRight && _level < LevelSteps.Length - 1)
                {
                    _level++;
                    DrawLevel();
                    DrawBest();
                    PlaySound(Note(pad, 60));
                }
            }

            return !_quit;
        }

        // Sleeps by small steps so that Esc stays responsive.
        private void Pause(int milliseconds)
        {
            for (int t = 0; t < milliseconds && !_quit; t += 10)
            {
                Thread.Sleep(10);
            }
        }

        // ------------------------------------------------------------------ Game

        private void TitleScreen()
        {
            _display.FillScreen(Back);
            DrawAllPads(false);
            DrawBest();
            DrawLevel();
            DrawEscHint();
            DrawHub("ECHO", null, Text);

            // A little introduction: the four pads light up clockwise, starting from the left
            int[] order = { PadLeft, PadUp, PadRight, PadDown };
            for (int i = 0; i < order.Length && !_quit; i++)
            {
                Flash(order[i], 120);
                Pause(30);
            }

            DrawStartHints(true);
        }

        private void PlayGame()
        {
            int target = LevelSteps[_level];

            _length = 0;
            DrawStartHints(false);
            DrawHub("READY", null, Text);
            Pause(700);

            while (!_quit)
            {
                _sequence[_length] = _random.Next(PadCount);
                _length++;

                DrawLength(_length, Label);
                ShowSequence();

                if (_quit)
                {
                    return;
                }

                ClearQueue();
                DrawLength(_length, PicoCalcColors.Green);

                int result = ReadSequence();
                if (_quit)
                {
                    return;
                }

                if (result == 0)
                {
                    GameOver();
                    return;
                }

                // The whole sequence was repeated
                if (_length > _best[_level])
                {
                    _best[_level] = _length;
                    DrawBest();
                }

                if (_length >= target)
                {
                    YouWin();
                    return;
                }

                // A short pause, then the next round: no sound, no message
                Pause(500);
            }
        }

        // The computer plays the sequence. It gets faster as it grows.
        private void ShowSequence()
        {
            int on;
            int gap;

            if (_length <= 5)
            {
                on = 420;
                gap = 160;
            }
            else if (_length <= 13)
            {
                on = 320;
                gap = 120;
            }
            else
            {
                on = 220;
                gap = 90;
            }

            Pause(400);

            for (int i = 0; i < _length && !_quit; i++)
            {
                int pad = _sequence[i];

                DrawPad(pad, true);
                PlaySound(Note(pad, on));
                Pause(on);
                DrawPad(pad, false);
                Pause(gap);
            }
        }

        // The player repeats the sequence. Returns 1 if it is right, 0 at the first mistake or when a key comes
        // too late (_failedStep is then the step that was missed), or if Esc was pressed (the caller checks _quit).
        private int ReadSequence()
        {
            for (int i = 0; i < _length; i++)
            {
                int pad = WaitPress(InputTimeoutMs);
                if (pad == -1)
                {
                    return 0;
                }

                if (pad == -2)
                {
                    _failedStep = i;
                    return 0;
                }

                // The pad lights up and sounds as soon as the key is down
                DrawPad(pad, true);
                PlaySound(Note(pad, TapMs));

                // It stays lit while the key is held (at least MinLitMs, at most MaxLitMs)
                Stopwatch watch = Stopwatch.StartNew();
                while (!_quit && (watch.ElapsedMilliseconds < MinLitMs
                    || (_held[pad] && watch.ElapsedMilliseconds < MaxLitMs)))
                {
                    Thread.Sleep(5);
                }

                DrawPad(pad, false);

                if (pad != _sequence[i])
                {
                    _failedStep = i;
                    return 0;
                }
            }

            return 1;
        }

        // The pad that should have been pressed blinks quickly, with a beep for each blink.
        private void GameOver()
        {
            int pad = _sequence[_failedStep];

            DrawHub("GAME", "OVER", PicoCalcColors.Red);
            Pause(250);

            for (int i = 0; i < 3 && !_quit; i++)
            {
                DrawPad(pad, true);
                PlaySound(ErrorBeep);
                Pause(60);
                DrawPad(pad, false);
                Pause(50);
            }

            DrawStartHints(true);
        }

        private void YouWin()
        {
            DrawHub("YOU", "WIN!", PicoCalcColors.Yellow);
            PlaySound(WinSound);

            for (int i = 0; i < 4 && !_quit; i++)
            {
                DrawAllPads(true);
                Pause(200);
                DrawAllPads(false);
                Pause(200);
            }

            DrawStartHints(true);
        }

        // ------------------------------------------------------------------ Drawing

        // Lights a pad for a short time, with its note.
        private void Flash(int pad, int milliseconds)
        {
            DrawPad(pad, true);
            PlaySound(Note(pad, milliseconds));
            Pause(milliseconds);
            DrawPad(pad, false);
        }

        // A rounded pad. It is painted in the canvas, then sent to the screen in one transfer. The shape is always the
        // same, so a pad can be redrawn in another color without erasing it.
        private void DrawPad(int pad, bool lit)
        {
            PicoCalcCanvas canvas = _padCanvas;
            int color = lit ? BrightColors[pad] : DimColors[pad];

            // The rounded top and bottom, strip by strip...
            for (int s = 0; s < StripTop.Length; s++)
            {
                int inset = StripInset[s];
                int width = PadSize - 2 * inset;

                canvas.FillRect(inset, StripTop[s], width, StripHeight[s], color);
                canvas.FillRect(inset, PadSize - StripTop[s] - StripHeight[s], width, StripHeight[s], color);
            }

            // ...the straight part...
            canvas.FillRect(0, CornerRows, PadSize, PadSize - 2 * CornerRows, color);

            // ...and a lighter bar near the top edge
            canvas.FillRect(20, 8, PadSize - 40, 4, lit ? BrightHighlights[pad] : DimHighlights[pad]);

            canvas.DrawTo(_display, Origin + PadColumn[pad] * Cell + PadInset, Origin + PadRow[pad] * Cell + PadInset);
        }

        private void DrawAllPads(bool lit)
        {
            for (int pad = 0; pad < PadCount; pad++)
            {
                DrawPad(pad, lit);
            }
        }

        // The status in the center cell: one or two lines of text (scale 2), centered on the middle of the cell.
        private void DrawHub(string line1, string line2, int color)
        {
            _display.FillRect(Origin + Cell, Origin + Cell, Cell, Cell, Back);

            if (line2 == null)
            {
                DrawCenteredAt(line1, CenterY, color, 2);
            }
            else
            {
                DrawCenteredAt(line1, CenterY - 20, color, 2);
                DrawCenteredAt(line2, CenterY + 20, color, 2);
            }
        }

        // Draws a text centered horizontally on the center column, and vertically on centerY (what you see, not the
        // glyph box).
        private void DrawCenteredAt(string text, int centerY, int color, int scale)
        {
            int x = CenterX - PicoCalcDisplay.MeasureText(text, scale) / 2;
            _display.DrawText(x, centerY - GlyphMiddleRow * scale, text, color, Back, scale);
        }

        // The center cell: the length of the sequence in progress, in big digits.
        private void DrawLength(int length, int color)
        {
            _display.FillRect(Origin + Cell, Origin + Cell, Cell, Cell, Back);
            DrawCenteredAt(length.ToString(), CenterY, color, 5);
        }

        // Top right corner: the best score of the current level.
        private void DrawBest()
        {
            int x = Origin + 2 * Cell;

            _display.FillRect(x, Origin, Cell, Cell, Back);
            _display.DrawText(x + 6, Origin + 8, "BEST", Label, Back, 1);
            _display.DrawText(x + 6, Origin + 30, _best[_level].ToString(), Text, Back, 3);
        }

        // Top left corner: the level.
        private void DrawLevel()
        {
            _display.FillRect(Origin, Origin, Cell, Cell, Back);
            _display.DrawText(Origin + 6, Origin + 8, "LEVEL", Label, Back, 1);
            _display.DrawText(Origin + 6, Origin + 30, (_level + 1).ToString(), Text, Back, 3);
        }

        // Bottom left corner.
        private void DrawEscHint()
        {
            _display.DrawText(Origin + 6, HintY, "ESC: QUIT", Label, Back, 1);
        }

        // Bottom right corner, shown when a game can be started.
        private void DrawStartHints(bool visible)
        {
            int x = Origin + 2 * Cell;

            if (visible)
            {
                _display.DrawText(x + 6, HintY - 20, "</>: LEVEL", Label, Back, 1);
                _display.DrawText(x + 6, HintY, "ENTER: PLAY", Text, Back, 1);
            }
            else
            {
                _display.FillRect(x, HintY - 20, Cell, 36, Back);
            }
        }
    }
}
