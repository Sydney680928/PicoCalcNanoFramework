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

namespace SnakeGame
{
    internal class GameLevel
    {
        public readonly int Level;
        public readonly int Walls;
        public readonly int Shift;
        public readonly int HealthSpeed;
        public readonly int Target;
        public readonly int FoodValue;

        public GameLevel(int level, int walls, int shift, int healthSpeed, int target, int foodValue)
        {
            Level = level;
            Walls = walls;
            Shift = shift;
            HealthSpeed = healthSpeed;
            Target = target;
            FoodValue = foodValue;
        }
    }
}
