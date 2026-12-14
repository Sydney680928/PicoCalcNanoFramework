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

// MoonDrop - the game itself: terrain, physics, landing rules and score.
// No driver here: everything is in pixels, with fixed point positions and speeds (256 = 1 pixel),
// and the angle of the lander is a number of 15 degree steps (-6 to 6, 0 = upright, positive = tilted right).

using System;

namespace MoonDropGame
{
    internal enum LanderState
    {
        Flying,
        Landed,
        Crashed
    }

    internal enum CrashReason
    {
        None,
        OffPad,
        NotUpright,
        TooFast
    }

    internal class MoonDropEngine
    {
        public const int Width = 320;
        public const int One = 256;              // one pixel in fixed point
        public const int FramesPerSecond = 20;
        public const int PadCount = 3;
        public const int MaxFuel = 1000;
        public const int LowFuel = 200;
        public const int FootY = 9;              // feet below the center of the lander

        // ---- Tuning ----
        private const int Ceiling = 54;          // highest position of the center (the header is above)
        private const int Thrust = 22;           // speed added by the engine at each frame
        private const int BaseGravity = 7;       // + the level, up to MaxGravity
        private const int MaxGravity = 12;
        private const int MaxSpeed = 4 * One;    // per frame
        private const int FuelPerFrame = 2;
        private const int LandingFuel = 200;
        private const int SoftLandingFuel = 300;
        private const int CrashFuel = 150;

        // Limits for a landing, in the units shown on screen (pixels per second)
        public const int MaxLandingH = 8;
        public const int MaxLandingV = 15;
        private const int SoftH = 3;
        private const int SoftV = 8;

        // sin(0), sin(15) ... sin(90), times 256
        private static readonly int[] SinTable = { 0, 66, 128, 181, 222, 247, 256 };

        // Points of the lander that must not touch the ground (x, y around its center)
        private static readonly int[] HullX = { -11, 11, -7, 7, -7, 7, -6, 6, -4, 4, 0, 0 };
        private static readonly int[] HullY = { 9, 9, 9, 9, 4, 4, -4, -4, -8, -8, -8, 7 };

        /// <summary>Height of the ground (screen y) for each column, 0 to 320.</summary>
        public readonly int[] Ground = new int[Width + 1];

        public readonly int[] PadX = new int[PadCount];
        public readonly int[] PadY = new int[PadCount];
        public readonly int[] PadWidth = new int[PadCount];
        public readonly int[] PadFactor = new int[PadCount];

        private readonly Random _random = new Random();

        public int X;
        public int Y;
        public int Vx;
        public int Vy;
        public int Angle;
        public bool Thrusting;

        public int Fuel;
        public int Score;
        public int Level;

        public LanderState State;
        public CrashReason Reason;
        public int Gained;          // points of the last landing
        public bool Soft;           // the last landing was a perfect one

        public bool IsOver { get { return State != LanderState.Flying && Fuel == 0; } }

        public int PixelX { get { return X / One; } }
        public int PixelY { get { return Y / One; } }

        /// <summary>Horizontal speed in pixels per second (positive to the right).</summary>
        public int SpeedH { get { return Vx * FramesPerSecond / One; } }

        /// <summary>Vertical speed in pixels per second (positive downwards).</summary>
        public int SpeedV { get { return Vy * FramesPerSecond / One; } }

        /// <summary>Distance between the feet and the ground under the lander.</summary>
        public int Altitude
        {
            get
            {
                int altitude = Ground[Wrap(PixelX)] - PixelY - FootY - 1;
                return altitude < 0 ? 0 : altitude;
            }
        }

        public static int Sin(int angle)
        {
            return angle < 0 ? -SinTable[-angle] : SinTable[angle];
        }

        public static int Cos(int angle)
        {
            return SinTable[6 - (angle < 0 ? -angle : angle)];
        }

        public static int RotateX(int x, int y, int angle)
        {
            return (x * Cos(angle) - y * Sin(angle)) / One;
        }

        public static int RotateY(int x, int y, int angle)
        {
            return (x * Sin(angle) + y * Cos(angle)) / One;
        }

        public void NewGame()
        {
            Score = 0;
            Level = 1;
            Fuel = MaxFuel;
            NewAttempt();
        }

        /// <summary>A new ground and a lander coming from one side.</summary>
        public void NewAttempt()
        {
            NewGround();

            bool fromLeft = _random.Next(2) == 0;
            X = (fromLeft ? 40 + _random.Next(50) : 230 + _random.Next(50)) * One;
            Y = 70 * One;
            Vx = (fromLeft ? 1 : -1) * (One + _random.Next(One / 4));
            Vy = 0;
            Angle = 0;
            Thrusting = false;
            State = LanderState.Flying;
            Reason = CrashReason.None;
        }

        /// <summary>One frame. turn: -1, 0 or 1.</summary>
        public void Step(bool thrust, int turn)
        {
            if (State != LanderState.Flying)
                return;

            Angle += turn;
            if (Angle < -6) Angle = -6;
            if (Angle > 6) Angle = 6;

            Thrusting = thrust && Fuel > 0;

            int gravity = BaseGravity + Level;
            if (gravity > MaxGravity) gravity = MaxGravity;

            Vy += gravity;

            if (Thrusting)
            {
                Vx += Thrust * Sin(Angle) / One;
                Vy -= Thrust * Cos(Angle) / One;
                Fuel -= FuelPerFrame;
                if (Fuel < 0) Fuel = 0;
            }

            Vx = Limit(Vx);
            Vy = Limit(Vy);
            X += Vx;
            Y += Vy;

            // Leaving on one side brings the lander back on the other one.
            if (X < 0) X += Width * One;
            if (X >= Width * One) X -= Width * One;

            if (Y < Ceiling * One)
            {
                Y = Ceiling * One;
                if (Vy < 0) Vy = 0;
            }

            if (TouchesGround())
                Touch();
        }

        private static int Limit(int speed)
        {
            if (speed > MaxSpeed) return MaxSpeed;
            if (speed < -MaxSpeed) return -MaxSpeed;
            return speed;
        }

        private static int Wrap(int x)
        {
            if (x < 0) return x + Width;
            if (x >= Width) return x - Width;
            return x;
        }

        private bool TouchesGround()
        {
            for (int i = 0; i < HullX.Length; i++)
            {
                int x = Wrap(PixelX + RotateX(HullX[i], HullY[i], Angle));
                if (PixelY + RotateY(HullX[i], HullY[i], Angle) >= Ground[x])
                    return true;
            }

            return false;
        }

        private void Touch()
        {
            Thrusting = false;

            // Both feet must be on the same pad.
            int pad = -1;
            for (int i = 0; i < PadCount; i++)
                if (PixelX - 11 >= PadX[i] && PixelX + 11 <= PadX[i] + PadWidth[i])
                    pad = i;

            int h = SpeedH < 0 ? -SpeedH : SpeedH;
            int v = SpeedV;

            if (pad < 0)
                Reason = CrashReason.OffPad;
            else if (Angle != 0)
                Reason = CrashReason.NotUpright;
            else if (h > MaxLandingH || v > MaxLandingV)
                Reason = CrashReason.TooFast;

            if (Reason != CrashReason.None)
            {
                State = LanderState.Crashed;
                Gained = 0;
                Fuel -= CrashFuel;
                if (Fuel < 0) Fuel = 0;
                return;
            }

            State = LanderState.Landed;
            Y = (PadY[pad] - FootY - 1) * One;
            Soft = h <= SoftH && v <= SoftV;
            Gained = (Soft ? 150 : 100) * PadFactor[pad];
            Score += Gained;
            Fuel += Soft ? SoftLandingFuel : LandingFuel;
            if (Fuel > MaxFuel) Fuel = MaxFuel;
            Level++;
        }

        // A broken line with three flat pads, one in each third of the screen, in a random order.
        // Both ends have the same height, since the screen wraps around.
        private void NewGround()
        {
            int[] widths = { 56, 42, 32 };
            int[] factors = { 2, 3, 5 };

            for (int i = PadCount - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                int t = widths[i]; widths[i] = widths[j]; widths[j] = t;
                t = factors[i]; factors[i] = factors[j]; factors[j] = t;
            }

            int start = 240 + _random.Next(40);
            int x = 0;
            int y = start;
            Ground[0] = y;

            for (int pad = 0; pad < PadCount; pad++)
            {
                int padX = pad * 106 + 14 + _random.Next(80 - widths[pad]);
                Rough(ref x, ref y, padX);

                PadX[pad] = x;
                PadY[pad] = y;
                PadWidth[pad] = widths[pad];
                PadFactor[pad] = factors[pad];

                for (int i = 0; i < widths[pad]; i++)
                    Ground[++x] = y;
            }

            Rough(ref x, ref y, Width - 14);
            Segment(x, y, Width, start);
        }

        // Random segments from (x, y) to the column 'end'.
        private void Rough(ref int x, ref int y, int end)
        {
            while (x < end)
            {
                int nextX = x + 8 + _random.Next(12);
                if (nextX > end) nextX = end;

                int nextY = y - 30 + _random.Next(61);
                if (nextY < 210) nextY = 210 + _random.Next(20);
                if (nextY > 298) nextY = 298 - _random.Next(20);

                Segment(x, y, nextX, nextY);
                x = nextX;
                y = nextY;
            }
        }

        private void Segment(int x0, int y0, int x1, int y1)
        {
            for (int x = x0 + 1; x <= x1; x++)
                Ground[x] = y0 + (y1 - y0) * (x - x0) / (x1 - x0);
        }
    }
}
