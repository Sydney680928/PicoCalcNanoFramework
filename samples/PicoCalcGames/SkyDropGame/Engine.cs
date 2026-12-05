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

using System;

namespace SkyDropGame
{
    public enum GameEvent { None, Step, Catch, Bonus, Miss, GameOver }

    // Pure game logic: no display, keyboard or sound dependency.
    public class SkyDropEngine
    {
        public const int LaneCount = 3;
        public const int MaxMisses = 3;

        // The misses are erased when the score reaches these values (lower them to test the bonus).
        public const int FirstBonusScore = 200;
        public const int SecondBonusScore = 500;

        // Game B: a jumper leaving this step of the left lane may get caught in the palm tree,
        // and comes back later two steps further down.
        private const int HookStep = 3;
        private const int ReleaseStep = 5;
        private const int HookPercent = 30;

        // Number of positions per lane (left, center, right).
        private static readonly int[] Lengths = { 7, 6, 5 };

        // Cells[lane][step] == true means the "LCD segment" is lit.
        public readonly bool[][] Cells = new bool[LaneCount][];

        private readonly Random _random = new Random();
        private int _lane;

        public int Boat { get; private set; }
        public int Score { get; private set; }
        public int Misses { get; private set; }

        // Lane processed by the last tick (where a catch or a miss happened).
        public int LastLane { get; private set; }
        // Game B adds the palm tree and is a bit faster. Set it before Reset().
        public bool GameB { get; set; }

        // A jumper is hanging in the palm tree.
        public bool Hung { get; private set; }

        private int _hungTurns;

        public bool IsOver => Misses >= MaxMisses;

        // Delay between two ticks, in milliseconds.
        public int TickDelay => GameB
            ? (Score < 95 ? 390 - Score * 3 : 105)
            : (Score < 110 ? 450 - Score * 3 : 120);

        public SkyDropEngine()
        {
            for (int i = 0; i < LaneCount; i++) Cells[i] = new bool[Lengths[i]];
            Reset();
        }

        public void Reset()
        {
            for (int i = 0; i < LaneCount; i++) for (int j = 0; j < Cells[i].Length; j++) Cells[i][j] = false;
            Boat = 1;
            Score = 0;
            Misses = 0;
            _lane = 0;
            Hung = false;
        }

        public void MoveLeft() { if (Boat > 0) Boat--; }

        public void MoveRight() { if (Boat < LaneCount - 1) Boat++; }

        // Advances one lane per tick, like the original LCD rhythm.
        public GameEvent Tick()
        {
            if (IsOver) return GameEvent.GameOver;

            int lane = _lane;
            _lane = (_lane + 1) % LaneCount;
            LastLane = lane;

            bool[] cells = Cells[lane];
            int last = cells.Length - 1;
            GameEvent result = GameEvent.None;

            // A jumper leaving the last cell is either caught or lost.
            if (cells[last])
            {
                cells[last] = false;

                if (Boat == lane)
                {
                    Score++;
                    result = GameEvent.Catch;

                    if (Score == FirstBonusScore || Score == SecondBonusScore)
                    {
                        Misses = 0;
                        result = GameEvent.Bonus;
                    }
                }
                else
                {
                    Misses++;
                    if (IsOver) return GameEvent.GameOver;
                    result = GameEvent.Miss;
                }
            }

            bool justHooked = false;

            if (GameB && lane == 0 && !Hung && cells[HookStep] && _random.Next(100) < HookPercent)
            {
                cells[HookStep] = false;
                Hung = true;
                _hungTurns = 3 + _random.Next(10);
                justHooked = true;
                if (result == GameEvent.None) result = GameEvent.Step;
            }

            for (int i = last; i > 0; i--)
            {
                if (cells[i - 1])
                {
                    cells[i] = true;
                    cells[i - 1] = false;
                    if (result == GameEvent.None) result = GameEvent.Step;
                }
            }

            // Done after the moves, so that the released jumper stays a full turn on its step.
            if (lane == 0 && Hung && !justHooked)
            {
                if (_hungTurns > 0) _hungTurns--;

                if (_hungTurns == 0 && !cells[ReleaseStep])
                {
                    cells[ReleaseStep] = true;
                    Hung = false;
                    if (result == GameEvent.None) result = GameEvent.Step;
                }
            }

            if (CanSpawn(lane) && _random.Next(100) < 35)
            {
                cells[0] = true;
                if (result == GameEvent.None) result = GameEvent.Step;
            }

            // Never leave the sky empty.
            if (Count() == 0) cells[0] = true;

            return result;
        }

        private bool CanSpawn(int lane)
        {
            // Keep a gap in the lane and limit the total for a fair start.
            return !Cells[lane][0] && !Cells[lane][1] && Count() + (Hung ? 1 : 0) < 2 + Score / 10;
        }

        private int Count()
        {
            int n = 0;
            for (int l = 0; l < LaneCount; l++)
                for (int i = 0; i < Cells[l].Length; i++)
                    if (Cells[l][i]) n++;
            return n;
        }
    }
}
