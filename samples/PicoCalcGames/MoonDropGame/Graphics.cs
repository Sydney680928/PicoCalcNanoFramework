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

// MoonDrop - original vector drawings.
//
// Everything that moves is drawn in a small canvas: first the piece of scenery behind it (stars, ground, pads),
// then the drawing on top, and the canvas is sent to the screen in one go. No flicker, and nothing to erase.

using System;
using PicoCalcNano;

namespace MoonDropGame
{
    internal class Graphics
    {
        public const int ShipSize = 44;
        public const int HeaderHeight = 32;

        private const int StripWidth = 64;
        private const int StripHeight = 128;
        private const int StripTop = PicoCalcDisplay.Height - StripHeight;   // the ground is never higher
        private const int StarCount = 48;

        private const int SpaceColor = PicoCalcColors.Black;
        private const int GroundColor = 0xC0C0C0;
        private const int PadColor = PicoCalcColors.Yellow;
        private const int HullColor = PicoCalcColors.White;
        private const int LegColor = 0xD0A030;
        private const int FlameColor = 0xFF9000;
        private const int FlameCoreColor = PicoCalcColors.Yellow;
        private const int StarColor = 0x808080;

        // Lines of the lander, upright, around its center: x0, y0, x1, y1
        private static readonly int[] Hull =
        {
            -3, -8, 3, -8,   3, -8, 6, -4,   6, -4, 6, 0,   6, 0, -6, 0,   -6, 0, -6, -4,   -6, -4, -3, -8,   // cabin
            -7, 1, 7, 1,   7, 1, 7, 4,   7, 4, -7, 4,   -7, 4, -7, 1,                                         // base
            -2, 5, 2, 5,   -2, 5, -3, 7,   2, 5, 3, 7                                                         // nozzle
        };

        private static readonly int[] Legs =
        {
            -6, 4, -9, 9,   6, 4, 9, 9,   -11, 9, -7, 9,   7, 9, 11, 9
        };

        private static readonly string[] Labels = { "", "", "x2", "x3", "", "x5" };

        private readonly MoonDropEngine _engine;
        private readonly PicoCalcDisplay _display;
        private readonly PicoCalcCanvas _ship = new PicoCalcCanvas(ShipSize, ShipSize);
        private readonly int[] _starX = new int[StarCount];
        private readonly int[] _starY = new int[StarCount];
        private int _shipX = -1;
        private int _shipY;
        private int _flame;

        public Graphics(MoonDropEngine engine, PicoCalcDisplay display)
        {
            _engine = engine;
            _display = display;

            var random = new Random();
            for (int i = 0; i < StarCount; i++)
            {
                _starX[i] = random.Next(PicoCalcDisplay.Width);
                _starY[i] = HeaderHeight + 4 + random.Next(170);
            }
        }

        /// <summary>Stars and ground. The header area is cleared too.</summary>
        public void DrawScene()
        {
            _display.FillRect(0, 0, PicoCalcDisplay.Width, StripTop, SpaceColor);

            for (int i = 0; i < StarCount; i++)
                if (_starY[i] < StripTop)
                    _display.DrawPixel(_starX[i], _starY[i], StarColor);

            var strip = new PicoCalcCanvas(StripWidth, StripHeight);
            for (int x = 0; x < PicoCalcDisplay.Width; x += StripWidth)
            {
                RenderScenery(strip, x, StripTop);
                strip.DrawTo(_display, x, StripTop);
            }

            _shipX = -1;
        }

        // The part of the scenery seen through a canvas placed at (left, top) on the screen.
        private void RenderScenery(PicoCalcCanvas canvas, int left, int top)
        {
            canvas.Clear(SpaceColor);

            for (int i = 0; i < StarCount; i++)
                canvas.SetPixel(_starX[i] - left, _starY[i] - top, StarColor);

            int[] ground = _engine.Ground;

            for (int column = 0; column < canvas.Width; column++)
            {
                int x = left + column;
                int y = ground[x];
                int previous = x > 0 ? ground[x - 1] : y;
                int high = y < previous ? y : previous;
                int low = y < previous ? previous : y;
                canvas.VLine(column, high - top, low - high + 1, GroundColor);
            }

            for (int i = 0; i < MoonDropEngine.PadCount; i++)
            {
                int x = _engine.PadX[i] - left;
                int y = _engine.PadY[i] - top;

                // Only the pads seen through this canvas (a label costs time).
                if (x >= canvas.Width || x + _engine.PadWidth[i] < 0 || y >= canvas.Height || y + 19 <= 0)
                    continue;

                canvas.FillRect(x, y, _engine.PadWidth[i] + 1, 2, PadColor);
                canvas.DrawText(x + _engine.PadWidth[i] / 2 - 8, y + 3, Labels[_engine.PadFactor[i]], PadColor, 1);
            }
        }

        /// <summary>Draws the lander where the engine says it is.</summary>
        public void DrawShip()
        {
            int x = Clamp(_engine.PixelX - ShipSize / 2, 0, PicoCalcDisplay.Width - ShipSize);
            int y = Clamp(_engine.PixelY - ShipSize / 2, HeaderHeight, PicoCalcDisplay.Height - ShipSize);

            // After a jump from one side of the screen to the other, the old drawing is not covered.
            if (_shipX >= 0 && (x - _shipX > 8 || _shipX - x > 8))
            {
                RenderScenery(_ship, _shipX, _shipY);
                _ship.DrawTo(_display, _shipX, _shipY);
            }

            RenderScenery(_ship, x, y);

            int cx = _engine.PixelX - x;
            int cy = _engine.PixelY - y;
            int angle = _engine.Angle;

            DrawLines(Hull, cx, cy, angle, HullColor);
            DrawLines(Legs, cx, cy, angle, LegColor);

            if (_engine.Thrusting)
            {
                _flame = 1 - _flame;
                int length = _flame == 0 ? 15 : 12;
                DrawLine(-2, 8, 0, length, cx, cy, angle, FlameColor);
                DrawLine(2, 8, 0, length, cx, cy, angle, FlameColor);
                DrawLine(0, 8, 0, length - 4, cx, cy, angle, FlameCoreColor);
            }

            _ship.DrawTo(_display, x, y);
            _shipX = x;
            _shipY = y;
        }

        /// <summary>The lander breaks into pieces.</summary>
        public void Explode()
        {
            const int size = 64;
            const int pieces = 14;

            var canvas = new PicoCalcCanvas(size, size);
            var random = new Random();

            int x = Clamp(_engine.PixelX - size / 2, 0, PicoCalcDisplay.Width - size);
            int y = Clamp(_engine.PixelY - size / 2, HeaderHeight, PicoCalcDisplay.Height - size);
            int cx = _engine.PixelX - x;
            int cy = _engine.PixelY - y;

            // Positions and speeds of the pieces, 16 = 1 pixel
            var px = new int[pieces];
            var py = new int[pieces];
            var vx = new int[pieces];
            var vy = new int[pieces];

            for (int i = 0; i < pieces; i++)
            {
                px[i] = cx * 16;
                py[i] = cy * 16;
                vx[i] = random.Next(97) - 48;
                vy[i] = -8 - random.Next(48);
            }

            for (int frame = 0; frame < 20; frame++)
            {
                RenderScenery(canvas, x, y);

                if (frame < 6)
                {
                    canvas.DrawCircle(cx, cy, 4 + frame * 4, FlameColor);
                    canvas.DrawCircle(cx, cy, 2 + frame * 3, FlameCoreColor);
                }

                for (int i = 0; i < pieces; i++)
                {
                    px[i] += vx[i];
                    py[i] += vy[i];
                    vy[i] += 5;

                    int column = x + px[i] / 16;
                    if (column >= 0 && column < PicoCalcDisplay.Width && y + py[i] / 16 >= _engine.Ground[column] - 1)
                    {
                        py[i] = (_engine.Ground[column] - 2 - y) * 16;   // the piece stays on the ground
                        vx[i] = 0;
                        vy[i] = 0;
                    }

                    int color = i % 3 == 0 ? LegColor : HullColor;
                    int dx = i % 2 == 0 ? 3 : 1;
                    canvas.DrawLine(px[i] / 16, py[i] / 16, px[i] / 16 + dx, py[i] / 16 + 3 - dx, color);
                }

                canvas.DrawTo(_display, x, y);
                System.Threading.Thread.Sleep(40);
            }

            _shipX = -1;
        }

        private void DrawLines(int[] lines, int cx, int cy, int angle, int color)
        {
            for (int i = 0; i < lines.Length; i += 4)
                DrawLine(lines[i], lines[i + 1], lines[i + 2], lines[i + 3], cx, cy, angle, color);
        }

        private void DrawLine(int x0, int y0, int x1, int y1, int cx, int cy, int angle, int color)
        {
            _ship.DrawLine(cx + MoonDropEngine.RotateX(x0, y0, angle), cy + MoonDropEngine.RotateY(x0, y0, angle),
                           cx + MoonDropEngine.RotateX(x1, y1, angle), cy + MoonDropEngine.RotateY(x1, y1, angle), color);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
