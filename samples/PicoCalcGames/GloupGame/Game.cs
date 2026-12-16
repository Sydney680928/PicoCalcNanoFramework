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

// GloupGame - a maze game for the PicoCalc (.NET nanoFramework).
//
// Step 3: four ghosts, each with its own way of hunting, alternating between scatter and chase.
//
// Controls: arrows move Gloup (a direction pressed early is remembered until it becomes possible).
// F1 / F2 change the speed, F3 shows the frame rate and where the time goes,
// F4 shows the tile each ghost is aiming at, Enter replays after a game over, Esc quits.
//
// NuGet packages / references: PicoCalcNano.Display, PicoCalcNano.Keyboard, PicoCalcNano.Sound,
// nanoFramework.System.Diagnostics.Stopwatch, and a reference to the GameInterfaces project.

using System;
using System.Diagnostics;
using System.Threading;
using GameInterfaces;
using PicoCalcNano;

namespace GloupGame
{
    public class Game : IGame
    {
        // ---- The maze: '#' wall, '-' door, '.' pellet, 'o' power pellet, ' ' empty ----
        private static readonly string[] Maze =
        {
            "############################",
            "#..........................#",
            "#.####.#####.##.#####.####.#",
            "#o####.#####.##.#####.####o#",
            "#.####.#####.##.#####.####.#",
            "#..........................#",
            "#.####.##.########.##.####.#",
            "#.####.##.########.##.####.#",
            "#......##....##....##......#",
            "######.#####.##.#####.######",
            "######.#####.##.#####.######",
            "######.##..........##.######",
            "######.##.###--###.##.######",
            "######.##.#      #.##.######",
            "..........#      #..........",
            "######.##.#      #.##.######",
            "######.##.########.##.######",
            "######.##..........##.######",
            "######.##.########.##.######",
            "#............##............#",
            "#.####.#####.##.#####.####.#",
            "#.####.#####.##.#####.####.#",
            "#o..##................##..o#",
            "###.##.##.########.##.##.###",
            "###.##.##.########.##.##.###",
            "#......##....##....##......#",
            "#.##########.##.##########.#",
            "#..........................#",
            "############################",
        };

        private const int Cols = 28;
        private const int Rows = 29;
        private const int Tile = 10;
        private const int OriginX = (PicoCalcDisplay.Width - Cols * Tile) / 2;   // 20
        private const int OriginY = 27;

        private const byte Empty = 0;
        private const byte Wall = 1;
        private const byte Door = 2;
        private const byte Pellet = 3;
        private const byte Power = 4;

        // ---- Feel: these are the values to play with ----
        private const int FirstLevelSpeed = 70; // Gloup's speed at level 1, in pixels per second
        private const int LastLevelSpeed = 100; // ...and his top speed
        private const int SpeedPerLevel = 5;
        private const int GhostPercent = 90;    // the ghost's speed at level 1, in percent of Gloup's
        private const int GhostPercentPerLevel = 1;
        private const int GhostMaxPercent = 97;
        private const int PelletCost = 1000;    // eating takes time, like in the arcade: a pellet costs Gloup 1 pixel
        private const int PowerCost = 3000;     // of travel (about 10%), a power pellet 3. In thousandths of a pixel.
        private const int HitDistance = 7;      // caught when both centers are closer than this, on both axes
        private const int StartLives = 3;
        private const int SpeedStep = 5;        // F1 / F2
        private const int LateTurn = 5;         // a turn is still accepted this many pixels after the junction
        private const int MaxFrameMs = 50;      // after a longer pause (GC...), the game slows down instead of jumping
        private const int FrameMs = 20;

        // ---- Directions: Up, Left, Down, Right ----
        private const int None = -1;
        private static readonly int[] DirX = { 0, -1, 0, 1 };
        private static readonly int[] DirY = { -1, 0, 1, 0 };

        // ---- Colors ----
        private const int Back = PicoCalcColors.Black;
        private const int WallFill = 0x0B1650;
        private const int WallEdge = 0x2F6BFF;
        private const int DoorColor = 0xFF8AC0;
        private const int PelletColor = 0xFFD9A0;
        private const int Body = 0x70E030;
        private const int Mouth = 0x801020;
        private const int Key = 0xFF00FF;       // transparent color of the sprites
        private const int Label = 0xA0A0A0;
        private const int Horn = 0xFFE9B0;

        // ---- Ghosts, in this order: red (the chaser), pink (the ambusher), cyan (the accomplice), orange (the coward) ----
        private const int GhostCount = 4;
        private const int Red = 0;
        private const int Pink = 1;
        private const int Cyan = 2;
        private const int Orange = 3;

        private static readonly int[] GhostColors = { 0xFF4038, 0xFF8AD8, 0x30E0F0, 0xFF9A20 };
        private static readonly int[] ReleaseMs = { 2500, 5000, 9000, 13000 };
        private static readonly int[] HomeX = { 128, 142, 114, 156 };
        private static readonly int[] CornerX = { 250, 20, 270, 0 };
        private static readonly int[] CornerY = { -30, -30, 300, 300 };
        private const int FearRadius = 8 * Tile;    // the coward gives up when he gets this close

        // Durations of the phases, starting with scatter. After the last one, it is chase for good.
        private static readonly int[] PhaseMs = { 7000, 20000, 7000, 20000, 5000, 20000 };
        private int _phase, _phaseMs;

        private const int InHouse = 0;
        private const int Leaving = 1;
        private const int Hunting = 2;

        private const int HouseX = 13 * Tile + Tile / 2;
        private const int HouseY = 14 * Tile;
        private const int ExitY = 11 * Tile;

        // Same coordinates as Gloup
        private readonly int[] _gx = new int[GhostCount];
        private readonly int[] _gy = new int[GhostCount];
        private readonly int[] _gdir = new int[GhostCount];
        private readonly int[] _gstate = new int[GhostCount];
        private readonly int[] _gwait = new int[GhostCount];
        private readonly bool[] _greverse = new bool[GhostCount];
        private int _gtravel, _gbudget;
        private PicoCalcCanvas[] _ghostSprites; // per ghost: 4 directions x 2 frames

        // Debug (F4): where each marker is drawn, or -1000 when it is not
        private const int NoMarker = -1000;
        private readonly int[] _markX = new int[GhostCount];
        private readonly int[] _markY = new int[GhostCount];
        private bool _debug;
        private bool _toggleDebug;

        private int _budget;                    // distances to travel, in thousandths of a pixel
        private int _lives, _level, _speedOffset;
        private bool _heroVisible, _ghostsVisible;
        private bool _enter;

        // ---- Hero. (_x, _y) is the top left corner of his tile, in maze pixels ----
        private const int StartX = 13 * Tile + Tile / 2;
        private const int StartY = 22 * Tile;
        private const int SpriteSize = 13;
        private const int SpriteOffset = (Tile - SpriteSize) / 2;    // -1
        private int _x, _y, _dir, _facing, _travel;

        private readonly byte[] _map = new byte[Cols * Rows];
        private int _pellets;
        private int _score;

        private PicoCalcDisplay _display;
        private PicoCalcCanvas[] _sprites;      // 4 directions x 3 mouth openings
        // ---- Rendering. The interpreter is slow and Array.Copy is native: everything that can be drawn once is drawn
        // once, as RGB565 bytes, and a frame is only made of copies. ----
        private const int MaxJump = 11;         // beyond this distance, the old and new positions are sent separately
        private readonly byte[][] _cells = new byte[Cols * Rows][];     // the image of each tile of the maze
        private byte[][] _wallTiles;            // wall images, by neighborhood (256 possible)
        private byte[] _emptyTile, _pelletTile, _powerTile, _doorTile;
        private byte[][] _buffers;              // transfer buffers, by size (WriteRaw sends a whole array)
        private PicoCalcSprite[] _heroImages, _ghostImages;
        private PicoCalcSprite _deathImage;
        private readonly int[] _eaten = new int[8];     // tiles emptied since the last frame
        private int _eatenCount;

        // Time spent in milliseconds, for F3
        private Stopwatch _clock;
        private long _tLogic, _tCompose, _tSend;

        // Written by the keyboard thread, read by the game loop
        private int _wanted = None;
        private int _speedRequest;
        private bool _toggleStats;
        private bool _quit;
        private bool _showStats;

        public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
        {
            _display = display;
            _quit = false;
            for (int g = 0; g < GhostCount; g++)
            {
                _markX[g] = NoMarker;
                _markY[g] = NoMarker;
            }

            Prepare();

            keyboard.KeyDown += OnKeyDown;

            try
            {
                NewGame();
                Loop();
            }
            finally
            {
                keyboard.KeyDown -= OnKeyDown;
                _buffers = null;
                _wallTiles = null;
                _heroImages = null;
                _ghostImages = null;
                _deathImage = null;
                _sprites = null;
                _ghostSprites = null;
                display.FillScreen(Back);
            }
        }

        // Draws once everything the game will need.
        private void Prepare()
        {
            _clock = Stopwatch.StartNew();
            _buffers = new byte[25 * 25][];
            _wallTiles = new byte[256][];

            PicoCalcCanvas c = new PicoCalcCanvas(Tile, Tile);
            _emptyTile = MakeTile(c, Empty);
            _pelletTile = MakeTile(c, Pellet);
            _powerTile = MakeTile(c, Power);
            _doorTile = MakeTile(c, Door);

            BuildSprites();
            BuildGhostSprites();

            _heroImages = new PicoCalcSprite[_sprites.Length];
            for (int i = 0; i < _sprites.Length; i++) _heroImages[i] = new PicoCalcSprite(_sprites[i], Key);

            _ghostImages = new PicoCalcSprite[_ghostSprites.Length];
            for (int i = 0; i < _ghostSprites.Length; i++) _ghostImages[i] = new PicoCalcSprite(_ghostSprites[i], Key);
            _ghostSprites = null;
        }

        private byte[] MakeTile(PicoCalcCanvas c, byte type)
        {
            byte saved = _map[0];
            _map[0] = type;
            PaintTile(c, 0, 0, 0, 0);
            _map[0] = saved;
            return ToBytes(c);
        }

        private static byte[] ToBytes(PicoCalcCanvas c)
        {
            byte[] data = new byte[c.Width * c.Height * 2];
            int i = 0;
            for (int y = 0; y < c.Height; y++)
            {
                for (int x = 0; x < c.Width; x++)
                {
                    int rgb = c.GetPixel(x, y);
                    data[i++] = High(rgb);
                    data[i++] = Low(rgb);
                }
            }

            return data;
        }

        private static byte High(int rgb)
        {
            return (byte)(((rgb >> 16) & 0xF8) | (((rgb >> 8) & 0xFF) >> 5));
        }

        private static byte Low(int rgb)
        {
            return (byte)((((rgb >> 8) & 0x1C) << 3) | ((rgb & 0xFF) >> 3));
        }

        private void OnKeyDown(object sender, PicoCalcKeyEventArgs e)
        {
            switch (e.Code)
            {
                case PicoCalcKeys.Up: _wanted = 0; break;
                case PicoCalcKeys.Left: _wanted = 1; break;
                case PicoCalcKeys.Down: _wanted = 2; break;
                case PicoCalcKeys.Right: _wanted = 3; break;
                case PicoCalcKeys.F1: _speedRequest = -SpeedStep; break;
                case PicoCalcKeys.F2: _speedRequest = SpeedStep; break;
                case PicoCalcKeys.F3: _toggleStats = true; break;
                case PicoCalcKeys.F4: _toggleDebug = true; break;
                case PicoCalcKeys.Enter: _enter = true; break;
                case PicoCalcKeys.Esc: _quit = true; break;
            }
        }

        // ------------------------------------------------------------------ Game loop

        private void Loop()
        {
            Stopwatch clock = Stopwatch.StartNew();
            long last = 0;
            int frames = 0, worst = 0;
            long statsStart = 0;
            int[] oldGx = new int[GhostCount];
            int[] oldGy = new int[GhostCount];

            GetReady();
            last = clock.ElapsedMilliseconds;

            while (!_quit)
            {
                long now = clock.ElapsedMilliseconds;
                int dt = (int)(now - last);
                last = now;

                if (dt > worst) worst = dt;
                if (dt > MaxFrameMs) dt = MaxFrameMs;

                if (_speedRequest != 0)
                {
                    _speedOffset += _speedRequest;
                    _speedRequest = 0;
                    if (HeroSpeed() < 40) _speedOffset += SpeedStep;
                    if (HeroSpeed() > 150) _speedOffset -= SpeedStep;
                    DrawStatus("SPEED " + HeroSpeed().ToString());
                }

                if (_toggleStats)
                {
                    _toggleStats = false;
                    _showStats = !_showStats;
                    _display.FillRect(0, 0, PicoCalcDisplay.Width, 23, Back);
                    if (!_showStats)
                    {
                        DrawScore();
                        DrawLives();
                        DrawStatus("");
                    }
                }

                if (_toggleDebug)
                {
                    _toggleDebug = false;
                    _debug = !_debug;
                }

                int oldX = _x, oldY = _y, oldFrame = SpriteIndex();
                int oldGhostFrame = GhostFrame();
                for (int g = 0; g < GhostCount; g++)
                {
                    oldGx[g] = _gx[g];
                    oldGy[g] = _gy[g];
                }

                int oldScore = _score;

                long t0 = _clock.ElapsedMilliseconds;
                bool caught = Tick(dt);
                _tLogic += _clock.ElapsedMilliseconds - t0;

                if (_x != oldX || _y != oldY || SpriteIndex() != oldFrame)
                {
                    Redraw(oldX, oldY, _x, _y);
                }

                for (int g = 0; g < GhostCount; g++)
                {
                    if (_gx[g] != oldGx[g] || _gy[g] != oldGy[g]
                        || (_gstate[g] != InHouse && GhostFrame() != oldGhostFrame))
                    {
                        Redraw(oldGx[g], oldGy[g], _gx[g], _gy[g]);
                    }
                }

                FlushEaten();
                UpdateMarkers();

                if (_score != oldScore) DrawScore();

                if (_pellets == 0 || caught)
                {
                    if (_pellets == 0) LevelCleared();
                    else LoseLife();

                    if (_quit) break;
                    GetReady();
                    last = clock.ElapsedMilliseconds;
                    continue;
                }

                frames++;
                if (now - statsStart >= 1000)
                {
                    if (_showStats)
                    {
                        DrawStats(frames, worst);
                    }

                    _tLogic = 0;
                    _tCompose = 0;
                    _tSend = 0;

                    frames = 0;
                    worst = 0;
                    statsStart = now;
                }

                int spent = (int)(clock.ElapsedMilliseconds - now);
                Thread.Sleep(spent < FrameMs ? FrameMs - spent : 1);
            }
        }

        // Frames per second, then the average milliseconds per frame spent in the game logic (L), in building the
        // images (C) and in sending them to the screen (S), then the longest frame (max).
        private void DrawStats(int frames, int worst)
        {
            if (frames < 1) frames = 1;
            long div = frames;
            string text = frames.ToString() + "fps  L" + (_tLogic / div).ToString() + " C" + (_tCompose / div).ToString()
                + " S" + (_tSend / div).ToString() + "  max" + worst.ToString();

            _display.FillRect(0, 5, PicoCalcDisplay.Width, 16, Back);
            _display.DrawText(4, 5, text, Label, Back, 1);
        }

        private int HeroSpeed()
        {
            int speed = FirstLevelSpeed + (_level - 1) * SpeedPerLevel;
            if (speed > LastLevelSpeed) speed = LastLevelSpeed;
            return speed + _speedOffset;
        }

        private int GhostSpeed()
        {
            int percent = GhostPercent + (_level - 1) * GhostPercentPerLevel;
            if (percent > GhostMaxPercent) percent = GhostMaxPercent;
            return HeroSpeed() * percent / 100;
        }

        // Advances Gloup and the ghosts by dt milliseconds. Returns true if Gloup is caught.
        // They move in turn, one pixel at a time, so that they can't cross each other between two frames.
        private bool Tick(int dt)
        {
            UpdatePhase(dt);

            for (int g = 0; g < GhostCount; g++)
            {
                if (_gstate[g] == InHouse)
                {
                    _gwait[g] -= dt;
                    if (_gwait[g] <= 0) _gstate[g] = Leaving;
                }
            }

            _budget += dt * HeroSpeed();
            _gbudget += dt * GhostSpeed();

            while (_budget >= 1000 || _gbudget >= 1000)
            {
                if (_budget >= 1000)
                {
                    _budget -= 1000;
                    if (!StepOnePixel()) _budget = 0;
                    if (Touching()) return true;
                    if (_pellets == 0) return false;
                }

                if (_gbudget >= 1000)
                {
                    _gbudget -= 1000;
                    _gtravel++;

                    for (int g = 0; g < GhostCount; g++)
                    {
                        if (_gstate[g] != InHouse) StepGhost(g);
                    }

                    if (Touching()) return true;
                }
            }

            return false;
        }

        private bool Chasing()
        {
            return _phase >= PhaseMs.Length || (_phase & 1) == 1;
        }

        private void UpdatePhase(int dt)
        {
            if (_phase >= PhaseMs.Length) return;

            _phaseMs -= dt;
            if (_phaseMs > 0) return;

            _phase++;
            if (_phase < PhaseMs.Length) _phaseMs = PhaseMs[_phase];

            // Each change of phase makes the ghosts turn around
            for (int g = 0; g < GhostCount; g++)
            {
                if (_gstate[g] == Hunting) _greverse[g] = true;
            }
        }

        private bool Touching()
        {
            for (int g = 0; g < GhostCount; g++)
            {
                if (_gstate[g] == InHouse) continue;

                int dx = _x - _gx[g], dy = _y - _gy[g];
                if (dx < HitDistance && dx > -HitDistance && dy < HitDistance && dy > -HitDistance) return true;
            }

            return false;
        }

        private void StepGhost(int g)
        {
            if (_gstate[g] == Leaving)
            {
                // To the middle of the house, up through the door, then off to the left
                if (_gx[g] < HouseX) { _gdir[g] = 3; _gx[g]++; }
                else if (_gx[g] > HouseX) { _gdir[g] = 1; _gx[g]--; }
                else
                {
                    _gdir[g] = 0;
                    _gy[g]--;
                    if (_gy[g] == ExitY)
                    {
                        _gdir[g] = 1;
                        _gstate[g] = Hunting;
                        _greverse[g] = false;
                    }
                }

                return;
            }

            if (_greverse[g])
            {
                _greverse[g] = false;
                _gdir[g] ^= 2;

                bool aligned = _gx[g] % Tile == 0 && _gy[g] % Tile == 0;
                if (aligned && !CanGo(_gx[g], _gy[g], _gdir[g])) _gdir[g] = ChooseGhostDir(g);
            }
            else if (_gx[g] % Tile == 0 && _gy[g] % Tile == 0 && _gx[g] >= 0 && _gx[g] <= (Cols - 1) * Tile)
            {
                _gdir[g] = ChooseGhostDir(g);
            }

            _gx[g] += DirX[_gdir[g]];
            _gy[g] += DirY[_gdir[g]];

            if (_gx[g] <= -Tile) _gx[g] += (Cols + 1) * Tile;
            else if (_gx[g] >= Cols * Tile) _gx[g] -= (Cols + 1) * Tile;
        }

        // The point a ghost is heading for. This is the only thing that differs from one ghost to another.
        private void GetTarget(int g, out int tx, out int ty)
        {
            tx = CornerX[g];
            ty = CornerY[g];
            if (!Chasing()) return;

            int fx = DirX[_facing] * Tile, fy = DirY[_facing] * Tile;

            switch (g)
            {
                case Red:
                    // Gloup himself
                    tx = _x;
                    ty = _y;
                    break;

                case Pink:
                    // Four tiles in front of Gloup
                    tx = _x + 4 * fx;
                    ty = _y + 4 * fy;
                    break;

                case Cyan:
                    // Take the point two tiles in front of Gloup, and go to the opposite of the red ghost
                    tx = 2 * (_x + 2 * fx) - _gx[Red];
                    ty = 2 * (_y + 2 * fy) - _gy[Red];
                    break;

                case Orange:
                    // Gloup while he is far away, his own corner as soon as he is close
                    int dx = _x - _gx[g], dy = _y - _gy[g];
                    if (dx * dx + dy * dy > FearRadius * FearRadius)
                    {
                        tx = _x;
                        ty = _y;
                    }
                    break;
            }
        }

        // At each tile a ghost takes the exit that brings him closest to his target. He never turns back
        // (except when the phase changes): that is what makes it possible to shake him off.
        private int ChooseGhostDir(int g)
        {
            int tx, ty;
            GetTarget(g, out tx, out ty);

            int best = _gdir[g] ^ 2;
            int bestDistance = int.MaxValue;

            for (int dir = 0; dir < 4; dir++)
            {
                if (dir == (_gdir[g] ^ 2) || !CanGo(_gx[g], _gy[g], dir)) continue;

                int dx = _gx[g] + DirX[dir] * Tile - tx;
                int dy = _gy[g] + DirY[dir] * Tile - ty;
                int distance = dx * dx + dy * dy;

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = dir;
                }
            }

            return best;
        }

        private void NewGame()
        {
            _score = 0;
            _lives = StartLives;
            _level = 1;
            LoadMaze();
            _display.FillScreen(Back);
            DrawMaze();
            DrawScore();
            DrawLives();
        }

        // Puts everyone back in place, shows READY, then lets the game start.
        private void GetReady()
        {
            _heroVisible = false;
            _ghostsVisible = false;
            ClearMarkers();
            Redraw(_x, _y, _x, _y);
            for (int g = 0; g < GhostCount; g++)
            {
                Redraw(_gx[g], _gy[g], _gx[g], _gy[g]);
            }

            _deathImage = null;
            ResetPositions();

            _heroVisible = true;
            _ghostsVisible = true;
            Redraw(_x, _y, _x, _y);
            for (int g = 0; g < GhostCount; g++)
            {
                Redraw(_gx[g], _gy[g], _gx[g], _gy[g]);
            }

            DrawStatus("LEVEL " + _level.ToString());
            DrawMessage("READY !", PicoCalcColors.Yellow);
            Pause(2000);
            DrawMazeRows(16, 19);
            DrawStatus("");

            if (_wanted != 1 && _wanted != 3) _wanted = 1;
        }

        private void ResetPositions()
        {
            _x = StartX;
            _y = StartY;
            _dir = None;
            _wanted = None;
            _facing = 3;
            _travel = 0;
            _budget = 0;
            _gbudget = 0;
            _gtravel = 0;
            _phase = 0;
            _phaseMs = PhaseMs[0];

            for (int g = 0; g < GhostCount; g++)
            {
                _gx[g] = HomeX[g];
                _gy[g] = HouseY;
                _gdir[g] = 0;
                _gstate[g] = InHouse;
                _gwait[g] = ReleaseMs[g];
                _greverse[g] = false;
            }
        }

        // ------------------------------------------------------------------ Debug markers (F4)

        private void UpdateMarkers()
        {
            for (int g = 0; g < GhostCount; g++)
            {
                int mx = NoMarker, my = NoMarker;

                if (_debug && _gstate[g] == Hunting)
                {
                    int tx, ty;
                    GetTarget(g, out tx, out ty);
                    mx = Snap(tx, Cols);
                    my = Snap(ty, Rows);
                }

                if (mx == _markX[g] && my == _markY[g]) continue;

                int oldX = _markX[g], oldY = _markY[g];
                _markX[g] = mx;
                _markY[g] = my;
                if (oldX != NoMarker) Compose(oldX, oldY, Tile, Tile);
                if (mx != NoMarker) Compose(mx, my, Tile, Tile);
            }
        }

        private void ClearMarkers()
        {
            for (int g = 0; g < GhostCount; g++)
            {
                int oldX = _markX[g], oldY = _markY[g];
                _markX[g] = NoMarker;
                _markY[g] = NoMarker;
                if (oldX != NoMarker) Compose(oldX, oldY, Tile, Tile);
            }
        }

        // The top left corner of the maze tile that contains v, kept inside the maze.
        private static int Snap(int v, int count)
        {
            int t = FloorDiv(v);
            if (t < 0) t = 0;
            if (t > count - 1) t = count - 1;
            return t * Tile;
        }

        private void LoseLife()
        {
            Pause(600);

            _ghostsVisible = false;
            ClearMarkers();
            for (int g = 0; g < GhostCount; g++)
            {
                Redraw(_gx[g], _gy[g], _gx[g], _gy[g]);
            }

            // Gloup shrinks, blinking, until he is gone
            PicoCalcCanvas death = new PicoCalcCanvas(SpriteSize, SpriteSize);
            for (int i = 0; i < 14 && !_quit; i++)
            {
                death.Clear(Key);
                death.FillCircle(SpriteSize / 2, SpriteSize / 2, 6 - i / 2,
                    (i & 1) == 0 ? Body : PicoCalcColors.White);
                _deathImage = new PicoCalcSprite(death, Key);
                Redraw(_x, _y, _x, _y);
                Pause(90);
            }

            _heroVisible = false;
            Redraw(_x, _y, _x, _y);
            Pause(400);

            _lives--;
            DrawLives();

            if (_lives > 0) return;

            DrawMessage("GAME OVER", PicoCalcColors.Red);
            DrawStatus("ENTER: PLAY");
            _enter = false;
            while (!_enter && !_quit) Thread.Sleep(20);
            if (!_quit) NewGame();
        }

        // Sleeps by small steps so that Esc stays responsive.
        private void Pause(int milliseconds)
        {
            for (int t = 0; t < milliseconds && !_quit; t += 10)
            {
                Thread.Sleep(10);
            }
        }

        // Moves Gloup by one pixel. Returns false if he can't move.
        private bool StepOnePixel()
        {
            int wanted = _wanted;

            if (wanted != None && wanted != _dir)
            {
                if (_dir != None && wanted == (_dir ^ 2))
                {
                    // Turning back is allowed at any time
                    _dir = wanted;
                }
                else
                {
                    bool horizontal = _dir == 1 || _dir == 3 || _dir == None;
                    int along = horizontal ? _x : _y;
                    int past = ((along % Tile) + Tile) % Tile;
                    if (_dir == 1 || _dir == 0) past = (Tile - past) % Tile;

                    if (_dir == None)
                    {
                        // At the start Gloup stands between two tiles: only left or right can start him
                        if (past == 0 ? CanGo(_x, _y, wanted) : (wanted == 1 || wanted == 3))
                        {
                            _dir = wanted;
                        }
                    }
                    else if (past <= LateTurn)
                    {
                        // On the junction, or just after it: step back onto it and turn
                        int jx = _x - DirX[_dir] * past;
                        int jy = _y - DirY[_dir] * past;

                        if (jx >= 0 && jx <= (Cols - 1) * Tile && CanGo(jx, jy, wanted))
                        {
                            _x = jx;
                            _y = jy;
                            _dir = wanted;
                        }
                    }
                }
            }

            if (_dir == None) return false;

            if (_x % Tile == 0 && _y % Tile == 0 && !CanGo(_x, _y, _dir))
            {
                return false;
            }

            _x += DirX[_dir];
            _y += DirY[_dir];
            _facing = _dir;
            _travel++;

            // The tunnel
            if (_x <= -Tile) _x += (Cols + 1) * Tile;
            else if (_x >= Cols * Tile) _x -= (Cols + 1) * Tile;

            Eat();
            return true;
        }

        // Can Gloup leave the tile whose top left corner is (x, y) in this direction?
        private bool CanGo(int x, int y, int dir)
        {
            if (x < 0 || x > (Cols - 1) * Tile)
            {
                return dir == 1 || dir == 3;    // in the tunnel, outside the maze
            }

            int col = x / Tile + DirX[dir];
            int row = y / Tile + DirY[dir];

            if (col < 0 || col >= Cols) return true;
            if (row < 0 || row >= Rows) return false;

            byte t = _map[row * Cols + col];
            return t != Wall && t != Door;
        }

        private void Eat()
        {
            if (_x < 0) return;

            int col = (_x + Tile / 2) / Tile;
            int row = (_y + Tile / 2) / Tile;
            if (col >= Cols) return;

            int i = row * Cols + col;
            if (_map[i] == Pellet)
            {
                _score += 10;
                _budget -= PelletCost;
            }
            else if (_map[i] == Power)
            {
                _score += 50;
                _budget -= PowerCost;
            }
            else return;

            _map[i] = Empty;
            _cells[i] = _emptyTile;
            if (_eatenCount < _eaten.Length) _eaten[_eatenCount++] = i;
            _pellets--;
        }

        private void LevelCleared()
        {
            DrawStatus("MIAM !");
            Pause(2000);

            _level++;
            LoadMaze();
            DrawMaze();
        }

        private void LoadMaze()
        {
            _pellets = 0;
            for (int row = 0; row < Rows; row++)
            {
                string line = Maze[row];
                for (int col = 0; col < Cols; col++)
                {
                    byte t = Empty;
                    switch (line[col])
                    {
                        case '#': t = Wall; break;
                        case '-': t = Door; break;
                        case '.': t = Pellet; _pellets++; break;
                        case 'o': t = Power; _pellets++; break;
                    }

                    _map[row * Cols + col] = t;
                }
            }

            // Every tile gets its image. Walls that have the same neighborhood share the same one.
            PicoCalcCanvas c = new PicoCalcCanvas(Tile, Tile);
            for (int row = 0; row < Rows; row++)
            {
                for (int col = 0; col < Cols; col++)
                {
                    int i = row * Cols + col;
                    switch (_map[i])
                    {
                        case Pellet: _cells[i] = _pelletTile; break;
                        case Power: _cells[i] = _powerTile; break;
                        case Door: _cells[i] = _doorTile; break;
                        case Wall:
                            int key = Neighborhood(col, row);
                            if (_wallTiles[key] == null)
                            {
                                PaintTile(c, col, row, 0, 0);
                                _wallTiles[key] = ToBytes(c);
                            }

                            _cells[i] = _wallTiles[key];
                            break;
                        default: _cells[i] = _emptyTile; break;
                    }
                }
            }

            _eatenCount = 0;
        }

        private int Neighborhood(int col, int row)
        {
            int key = 0, bit = 1;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (IsWall(col + dx, row + dy)) key |= bit;
                    bit <<= 1;
                }
            }

            return key;
        }

        // ------------------------------------------------------------------ Drawing

        private bool IsWall(int col, int row)
        {
            // Outside the maze counts as wall, so the outer border has no edge on its far side
            if (col < 0 || col >= Cols || row < 0 || row >= Rows) return true;
            return _map[row * Cols + col] == Wall;
        }

        // Paints one tile into a canvas, at (px, py).
        private void PaintTile(PicoCalcCanvas c, int col, int row, int px, int py)
        {
            if (col < 0 || col >= Cols || row < 0 || row >= Rows)
            {
                c.FillRect(px, py, Tile, Tile, Back);
                return;
            }

            byte t = _map[row * Cols + col];

            if (t == Wall)
            {
                c.FillRect(px, py, Tile, Tile, WallFill);

                bool n = IsWall(col, row - 1), s = IsWall(col, row + 1);
                bool w = IsWall(col - 1, row), e = IsWall(col + 1, row);
                int far = Tile - 2;

                if (!n) c.FillRect(px, py, Tile, 2, WallEdge);
                if (!s) c.FillRect(px, py + far, Tile, 2, WallEdge);
                if (!w) c.FillRect(px, py, 2, Tile, WallEdge);
                if (!e) c.FillRect(px + far, py, 2, Tile, WallEdge);

                // Inner corners
                if (n && w && !IsWall(col - 1, row - 1)) c.FillRect(px, py, 2, 2, WallEdge);
                if (n && e && !IsWall(col + 1, row - 1)) c.FillRect(px + far, py, 2, 2, WallEdge);
                if (s && w && !IsWall(col - 1, row + 1)) c.FillRect(px, py + far, 2, 2, WallEdge);
                if (s && e && !IsWall(col + 1, row + 1)) c.FillRect(px + far, py + far, 2, 2, WallEdge);
                return;
            }

            c.FillRect(px, py, Tile, Tile, Back);

            if (t == Pellet) c.FillRect(px + 4, py + 4, 2, 2, PelletColor);
            else if (t == Power) c.FillCircle(px + 5, py + 5, 3, PelletColor);
            else if (t == Door) c.FillRect(px, py + 4, Tile, 2, DoorColor);
        }

        // The whole maze, one row of tiles per transfer.
        private void DrawMaze()
        {
            DrawMazeRows(0, Rows - 1);
        }

        private void DrawMazeRows(int first, int last)
        {
            PicoCalcCanvas strip = new PicoCalcCanvas(Cols * Tile, Tile);

            for (int row = first; row <= last; row++)
            {
                for (int col = 0; col < Cols; col++)
                {
                    PaintTile(strip, col, row, col * Tile, 0);
                }

                strip.DrawTo(_display, OriginX, OriginY + row * Tile);
            }
        }

        private int GhostFrame()
        {
            return (_gtravel / 6) & 1;
        }

        private int GhostSpriteIndex(int g)
        {
            return g * 8 + _gdir[g] * 2 + (_gstate[g] == InHouse ? 0 : GhostFrame());
        }

        private void BuildGhostSprites()
        {
            _ghostSprites = new PicoCalcCanvas[GhostCount * 8];
            int m = SpriteSize / 2;

            for (int g = 0; g < GhostCount; g++)
            {
                int body = GhostColors[g];

                for (int dir = 0; dir < 4; dir++)
                {
                    for (int frame = 0; frame < 2; frame++)
                    {
                        PicoCalcCanvas c = new PicoCalcCanvas(SpriteSize, SpriteSize);
                        c.Clear(Key);

                        // Head, body, two little horns
                        c.FillCircle(m, m, 5, body);
                        c.FillRect(1, m, 11, 5, body);
                        c.FillRect(2, 0, 2, 3, Horn);
                        c.FillRect(9, 0, 2, 3, Horn);

                        // Feet, which alternate between the two frames
                        for (int x = 1; x < 12; x++)
                        {
                            if ((((x - 1 + frame * 2) / 2) & 1) == 0) c.FillRect(x, 11, 1, 2, body);
                        }

                        int dx = DirX[dir], dy = DirY[dir];
                        PaintEye(c, 2 + (dx > 0 ? 1 : 0), 4 + dy, dx, dy);
                        PaintEye(c, 7 + (dx > 0 ? 1 : 0), 4 + dy, dx, dy);

                        _ghostSprites[g * 8 + dir * 2 + frame] = c;
                    }
                }
            }
        }

        private int SpriteIndex()
        {
            int phase = (_travel / 4) & 3;              // closed, half, open, half
            int mouth = phase == 3 ? 1 : phase;
            return _facing * 3 + mouth;
        }

        // Gloup is drawn once for each direction and mouth opening, then only copied.
        private void BuildSprites()
        {
            _sprites = new PicoCalcCanvas[12];
            int m = SpriteSize / 2;

            for (int dir = 0; dir < 4; dir++)
            {
                for (int open = 0; open < 3; open++)
                {
                    PicoCalcCanvas c = new PicoCalcCanvas(SpriteSize, SpriteSize);
                    c.Clear(Key);
                    c.FillCircle(m, m, m, Body);

                    int dx = DirX[dir], dy = DirY[dir];
                    c.FillCircle(m + dx * 3, m + dy * 3, open + 1, Mouth);

                    if (dx != 0)
                    {
                        // Seen from the side: two eyes on top
                        PaintEye(c, m - 3 + dx, m - 4, dx, dy);
                        PaintEye(c, m + 1 + dx, m - 4, dx, dy);
                    }
                    else
                    {
                        int ey = dy < 0 ? m + 1 : m - 4;
                        PaintEye(c, m - 4, ey, dx, dy);
                        PaintEye(c, m + 2, ey, dx, dy);
                    }

                    _sprites[dir * 3 + open] = c;
                }
            }
        }

        private void PaintEye(PicoCalcCanvas c, int x, int y, int dx, int dy)
        {
            c.FillRect(x, y, 3, 3, PicoCalcColors.White);
            c.FillRect(x + 1 + dx, y + 1 + dy, dx != 0 ? 1 : 2, 2, Back);
        }

        // Rebuilds the smallest area that contains both the old and the new position of a character, and sends it in
        // one transfer: the old sprite is erased and the new one drawn at the same time, so nothing flickers.
        private void Redraw(int oldX, int oldY, int x, int y)
        {
            int dx = x - oldX, dy = y - oldY;
            if (dx < 0) dx = -dx;
            if (dy < 0) dy = -dy;

            if (dx > MaxJump || dy > MaxJump)
            {
                // Too far apart (the tunnel): two areas
                Compose(oldX + SpriteOffset, oldY + SpriteOffset, SpriteSize, SpriteSize);
                Compose(x + SpriteOffset, y + SpriteOffset, SpriteSize, SpriteSize);
            }
            else
            {
                Compose((x < oldX ? x : oldX) + SpriteOffset, (y < oldY ? y : oldY) + SpriteOffset,
                    SpriteSize + dx, SpriteSize + dy);
            }
        }

        // A pellet can stick out of Gloup's sprite when he eats it: its tile is refreshed on its own.
        private void FlushEaten()
        {
            for (int n = 0; n < _eatenCount; n++)
            {
                int i = _eaten[n];
                Compose((i % Cols) * Tile, (i / Cols) * Tile, Tile, Tile);
            }

            _eatenCount = 0;
        }

        // Builds an area (maze coordinates, at most 24 x 24) from the tile images and the characters that are in it,
        // then sends it to the screen.
        private void Compose(int left, int top, int w, int h)
        {
            long t0 = _clock.ElapsedMilliseconds;

            // Keep the area on the screen
            if (left < -OriginX) left = -OriginX;
            if (left > PicoCalcDisplay.Width - OriginX - w) left = PicoCalcDisplay.Width - OriginX - w;
            if (top > PicoCalcDisplay.Height - OriginY - h) top = PicoCalcDisplay.Height - OriginY - h;

            int key = h * 25 + w;
            byte[] buffer = _buffers[key];
            if (buffer == null)
            {
                buffer = new byte[w * h * 2];
                _buffers[key] = buffer;
            }

            // The background: one native copy per tile and per line
            int right = left + w, bottom = top + h;
            int y = top;
            while (y < bottom)
            {
                int row = FloorDiv(y);
                int yEnd = (row + 1) * Tile;
                if (yEnd > bottom) yEnd = bottom;
                int inY = y - row * Tile;

                int x = left;
                while (x < right)
                {
                    int col = FloorDiv(x);
                    int xEnd = (col + 1) * Tile;
                    if (xEnd > right) xEnd = right;

                    byte[] tile = (col >= 0 && col < Cols && row >= 0 && row < Rows) ? _cells[row * Cols + col] : _emptyTile;
                    int bytes = (xEnd - x) * 2;
                    int src = (inY * Tile + x - col * Tile) * 2;
                    int dst = ((y - top) * w + x - left) * 2;

                    for (int line = y; line < yEnd; line++)
                    {
                        Array.Copy(tile, src, buffer, dst, bytes);
                        src += Tile * 2;
                        dst += w * 2;
                    }

                    x = xEnd;
                }

                y = yEnd;
            }

            if (_debug)
            {
                for (int g = 0; g < GhostCount; g++)
                {
                    if (_markX[g] != NoMarker) DrawMarker(buffer, w, h, _markX[g] - left, _markY[g] - top, GhostColors[g]);
                }
            }

            if (_heroVisible)
            {
                PicoCalcSprite hero = _deathImage != null ? _deathImage : _heroImages[SpriteIndex()];
                hero.DrawInto(buffer, w, h, _x + SpriteOffset - left, _y + SpriteOffset - top);
            }

            if (_ghostsVisible)
            {
                for (int g = 0; g < GhostCount; g++)
                {
                    int sx = _gx[g] + SpriteOffset - left, sy = _gy[g] + SpriteOffset - top;
                    if (sx >= w || sy >= h || sx <= -SpriteSize || sy <= -SpriteSize) continue;

                    _ghostImages[GhostSpriteIndex(g)].DrawInto(buffer, w, h, sx, sy);
                }
            }

            long t1 = _clock.ElapsedMilliseconds;
            _display.WriteRaw(OriginX + left, OriginY + top, w, h, buffer);

            _tCompose += t1 - t0;
            _tSend += _clock.ElapsedMilliseconds - t1;
        }

        private static void DrawMarker(byte[] buffer, int w, int h, int mx, int my, int color)
        {
            byte hi = High(color), lo = Low(color);
            for (int j = 0; j < Tile; j++)
            {
                for (int i = 0; i < Tile; i++)
                {
                    if (i != 0 && j != 0 && i != Tile - 1 && j != Tile - 1) continue;

                    int x = mx + i, y = my + j;
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;

                    int d = (y * w + x) * 2;
                    buffer[d] = hi;
                    buffer[d + 1] = lo;
                }
            }
        }

        private static int FloorDiv(int v)
        {
            return v >= 0 ? v / Tile : -((-v + Tile - 1) / Tile);
        }

        private void DrawScore()
        {
            if (_showStats) return;
            _display.DrawText(OriginX, 5, "GLOUP  " + _score.ToString(), PicoCalcColors.White, Back, 1);
        }

        private void DrawStatus(string text)
        {
            if (_showStats) return;
            _display.FillRect(152, 5, 108, 16, Back);
            _display.DrawText(152, 5, text, Label, Back, 1);
        }

        private void DrawLives()
        {
            if (_showStats) return;
            PicoCalcCanvas c = new PicoCalcCanvas(3 * 15, SpriteSize);
            c.Clear(Back);
            for (int i = 0; i < _lives; i++)
            {
                c.DrawCanvas(_sprites[3 * 3 + 1], i * 15, 0, Key);
            }

            c.DrawTo(_display, 264, 6);
        }

        // A message under the ghost house. DrawMazeRows(16, 19) removes it.
        private void DrawMessage(string text, int color)
        {
            int x = (PicoCalcDisplay.Width - PicoCalcDisplay.MeasureText(text, 1)) / 2;
            _display.DrawText(x, OriginY + 17 * Tile - 3, text, color, Back, 1);
        }
    }

    // A sprite prepared for fast drawing: for each line, the runs of opaque pixels are found once,
    // then copied natively.
    internal class PicoCalcSprite
    {
        private readonly int _width;
        private readonly byte[] _data;
        private readonly int[] _runs;       // line, first column, length
        private readonly int _count;

        public PicoCalcSprite(PicoCalcCanvas source, int transparent)
        {
            _width = source.Width;
            _data = new byte[source.Width * source.Height * 2];
            int[] runs = new int[source.Width * source.Height * 3];
            int n = 0;

            // Colors come back from the canvas with 5/6/5 bits: compare them with the key reduced the same way
            PicoCalcCanvas probe = new PicoCalcCanvas(1, 1);
            probe.SetPixel(0, 0, transparent);
            int key = probe.GetPixel(0, 0);

            for (int y = 0; y < source.Height; y++)
            {
                int start = -1;
                for (int x = 0; x <= source.Width; x++)
                {
                    bool opaque = false;
                    if (x < source.Width)
                    {
                        int rgb = source.GetPixel(x, y);
                        opaque = rgb != key;
                        int i = (y * _width + x) * 2;
                        _data[i] = (byte)(((rgb >> 16) & 0xF8) | (((rgb >> 8) & 0xFF) >> 5));
                        _data[i + 1] = (byte)((((rgb >> 8) & 0x1C) << 3) | ((rgb & 0xFF) >> 3));
                    }

                    if (opaque && start < 0) start = x;
                    if (!opaque && start >= 0)
                    {
                        runs[n++] = y;
                        runs[n++] = start;
                        runs[n++] = x - start;
                        start = -1;
                    }
                }
            }

            _runs = new int[n];
            Array.Copy(runs, _runs, n);
            _count = n;
        }

        // Draws the sprite at (x, y) in a w x h buffer, clipped.
        public void DrawInto(byte[] buffer, int w, int h, int x, int y)
        {
            for (int r = 0; r < _count; r += 3)
            {
                int line = _runs[r];
                int dy = y + line;
                if (dy < 0 || dy >= h) continue;

                int sx = _runs[r + 1];
                int len = _runs[r + 2];
                int dx = x + sx;
                if (dx < 0) { len += dx; sx -= dx; dx = 0; }
                if (dx + len > w) len = w - dx;
                if (len <= 0) continue;

                Array.Copy(_data, (line * _width + sx) * 2, buffer, (dy * w + dx) * 2, len * 2);
            }
        }
    }
}
