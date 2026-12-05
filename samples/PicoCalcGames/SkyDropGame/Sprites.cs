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

using PicoCalcNano;

namespace SkyDropGame
{
    // Original drawings. Each character is drawn as a 2 x 2 pixel block.
    // '.' = background, '#' = black, 'P' = green, 'R' = red, 'S' = skin, 'W' = white, 'B' = light brown, 'G' = grey
    internal static class Sprites
    {
        public static readonly string[] Jumper =
        {
            "....PPPP....",
            "..PPWWPPPP..",
            ".PPWWPPPPPP.",
            "PPPPPPPPPPPP",
            "#..#....#..#",
            ".#..#..#..#.",
            "..#..##..#..",
            "...#.##.#...",
            "....####....",
            ".....##.....",
            "....#..#....",
            "...#....#..."
        };

        public static readonly string[] Boat =
        {
            "........................",
            "......WWWW..............",
            "......SSSS..............",
            ".......SS...............",
            "BBBB.RRRRRR.........BBBB",
            "BBBB.S.RR.S.........BBBB",
            "BBBBBBBBBBBBBBBBBBBBBBBB",
            ".BBWWBBBBBBBBBBBBBBWWBB.",
            "..BBBBBBBBBBBBBBBBBBBB..",
            "...BBBBBBBBBBBBBBBBBB...",
            "....BBBBBBBBBBBBBBBB...."
        };

        // The boat just after a rescue.
        public static readonly string[] BoatWithGuest =
        {
            "........................",
            "......WWWW....####......",
            "......SSSS....SSSS......",
            ".......SS......SS.......",
            "BBBB.RRRRRR..S####S.BBBB",
            "BBBB.S.RR.S....##...BBBB",
            "BBBBBBBBBBBBBBBBBBBBBBBB",
            ".BBWWBBBBBBBBBBBBBBWWBB.",
            "..BBBBBBBBBBBBBBBBBBBB..",
            "...BBBBBBBBBBBBBBBBBB...",
            "....BBBBBBBBBBBBBBBB...."
        };

        // A shark fin: one of these is shown on the right for each miss.
        public static readonly string[] SharkFin =
        {
            "............GG......",
            "..........GGGG......",
            "........GGGGGG......",
            ".......GGGGGGG......",
            ".....GGGGGGGGG......",
            "....GGGGGGGGGG......",
            "...GGGGGGGGGGGG.....",
            "..GGGGGGGGGGGGGG....",
            ".GGGGGGGGGGGGGGGG...",
            "WWGGGGGGGGGGGGGGWWWW",
            "TWWWWTTWWWWTTWWWWTTW",
            "TTTTTTTTTTTTTTTTTTTT"
        };

        public static readonly string[] Shark =
        {
            ".........GG.........",
            "........GGG.........",
            ".......GGGG.......G.",
            "....GGGGGGGGGG...GG.",
            "..GG#GGGGGGGGGGGGG..",
            ".GGGGGGGGGGGGGGGGG..",
            "..WWWWWGGGGGG....GG.",
            "....WWWWWW........G."
        };

        // A jumper who has lost the parachute, just above the water.
        public static readonly string[] Faller =
        {
            "..#......#..",
            "..#..##..#..",
            "...#.##.#...",
            "....####....",
            ".....##.....",
            ".....##.....",
            "....#..#....",
            "...#....#...",
            "..#......#..",
            "............",
            "............",
            "............"
        };

        public static readonly string[] Swimmer =
        {
            "................",
            ".....SSSSSS.....",
            ".#...SSSSSS...#.",
            ".##..SSSSSS..##.",
            "..##..SSSS..##..",
            "...##########...",
            ".....######.....",
            "W.WW.######.WW.W",
            ".WWWWWWWWWWWWWW.",
            "WWW.WWWWWWWW.WWW",
            "................"
        };

        // The same drawing, leaning like a pendulum: the top stays in place and the bottom moves
        // by 'swing' pattern pixels (-2 to 2). Two empty columns on each side give it room.
        public static PicoCalcCanvas MakeSwinging(string[] pattern, int background, int swing)
        {
            var rows = new string[pattern.Length];

            for (int y = 0; y < pattern.Length; y++)
            {
                int shift = 2 + swing * y / (pattern.Length - 1);
                rows[y] = new string('.', shift) + pattern[y] + new string('.', 4 - shift);
            }

            return Make(rows, background);
        }

        public static PicoCalcCanvas MakeCloud(int sky)
        {
            var canvas = new PicoCalcCanvas(56, 26);
            canvas.Clear(sky);
            canvas.FillCircle(13, 16, 9, PicoCalcColors.White);
            canvas.FillCircle(27, 12, 11, PicoCalcColors.White);
            canvas.FillCircle(42, 16, 9, PicoCalcColors.White);
            canvas.FillRect(13, 16, 30, 10, PicoCalcColors.White);
            return canvas;
        }

        public static PicoCalcCanvas MakeHelicopter(int sky)
        {
            const int body = 0x406040;

            var canvas = new PicoCalcCanvas(80, 36);
            canvas.Clear(sky);
            canvas.FillRect(8, 2, 64, 2, PicoCalcColors.Black);      // main rotor
            canvas.FillRect(39, 4, 3, 6, PicoCalcColors.Black);      // mast
            canvas.FillCircle(44, 19, 10, body);                     // cabin
            canvas.FillRect(30, 10, 15, 20, body);
            canvas.FillRect(4, 14, 28, 5, body);                     // tail
            canvas.FillRect(2, 8, 5, 14, body);
            canvas.FillCircle(47, 17, 5, PicoCalcColors.White);      // window
            canvas.FillRect(33, 15, 7, 14, PicoCalcColors.Black);    // open door
            canvas.FillRect(30, 30, 3, 3, PicoCalcColors.Black);     // skids
            canvas.FillRect(46, 29, 3, 4, PicoCalcColors.Black);
            canvas.FillRect(24, 33, 34, 2, PicoCalcColors.Black);
            return canvas;
        }

        // A small island with a palm tree bent towards the sky above it. Returns the part of the
        // picture starting at screen line 'top' (left edge of the screen), of the given size.
        public static PicoCalcCanvas MakeIsland(int sky, int top, int width, int height)
        {
            const int sand = 0xF0D080;
            const int trunk = 0x804000;
            const int leaf = 0x008000;

            var canvas = new PicoCalcCanvas(width, height);
            canvas.Clear(sky);

            // All the coordinates below are screen coordinates, shifted by 'top'.
            canvas.FillCircle(10, 310 - top, 24, sand);

            // Curved trunk: a few segments, 5 pixels wide.
            for (int i = 0; i < 5; i++)
            {
                canvas.DrawLine(8 + i, 290 - top, 10 + i, 250 - top, trunk);
                canvas.DrawLine(10 + i, 250 - top, 17 + i, 213 - top, trunk);
                canvas.DrawLine(17 + i, 213 - top, 31 + i, 180 - top, trunk);
                canvas.DrawLine(31 + i, 180 - top, 50 + i, 160 - top, trunk);
            }

            canvas.FillTriangle(53, 158 - top, 30, 178 - top, 32, 158 - top, leaf);
            canvas.FillTriangle(53, 158 - top, 30, 148 - top, 48, 142 - top, leaf);
            canvas.FillTriangle(53, 158 - top, 56, 140 - top, 71, 146 - top, leaf);
            canvas.FillTriangle(53, 158 - top, 73, 150 - top, 73, 165 - top, leaf);
            canvas.FillTriangle(53, 158 - top, 55, 178 - top, 42, 176 - top, leaf);
            canvas.FillTriangle(53, 158 - top, 73, 164 - top, 83, 179 - top, leaf);     // low leaf: it catches jumpers
            canvas.FillCircle(50, 163 - top, 3, trunk);              // coconuts
            canvas.FillCircle(57, 164 - top, 3, trunk);
            return canvas;
        }

        public static PicoCalcCanvas Make(string[] pattern, int background)
        {
            return Make(pattern, background, false);
        }

        public static PicoCalcCanvas Make(string[] pattern, int background, bool mirror)
        {
            var canvas = new PicoCalcCanvas(pattern[0].Length * 2, pattern.Length * 2);
            canvas.Clear(background);

            for (int y = 0; y < pattern.Length; y++)
            {
                string row = pattern[y];

                for (int x = 0; x < row.Length; x++)
                {
                    int color;

                    switch (row[mirror ? row.Length - 1 - x : x])
                    {
                        case '#': color = PicoCalcColors.Black; break;
                        case 'P': color = 0x00A030; break;           // parachute
                        case 'T': color = 0x30B8C8; break;           // water
                        case 'S': color = 0xFFC8A0; break;           // skin
                        case 'R': color = PicoCalcColors.Red; break;
                        case 'W': color = PicoCalcColors.White; break;
                        case 'B': color = 0xD89040; break;           // boat
                        case 'G': color = 0x505860; break;
                        default: continue;
                    }

                    canvas.FillRect(x * 2, y * 2, 2, 2, color);
                }
            }

            return canvas;
        }
    }
}
