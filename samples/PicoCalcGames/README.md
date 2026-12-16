# PicoCalc Games

Small games for the Clockwork **PicoCalc**, written in C# with [.NET nanoFramework](https://nanoframework.net/) and the
[`PicoCalcNano` drivers](../../README.md). The application is a game launcher: pick a game in the menu, play, quit, and
you are back in the menu. There are six games for now, **Snake**, **Pong**, **SkyDrop**, **MoonDrop**, **Echo** and **Gloup**, and more will come.

<img src="../../images/pico_games.png" title="" alt="PicoCalcGames" data-align="center" width="600">

## What is in the solution

Open `PicoCalcGames.sln` in Visual Studio (with the nanoFramework extension).

| Project | Type | Content |
|---|---|---|
| `PicoCalcGames` | Application | Launcher for a PicoCalc with a Raspberry Pi Pico or Pico 2 |
| `PicoCalcGamesEsp32` | Application | Launcher for a PicoCalc with a Waveshare ESP32-S3-Pico |
| `GameInterfaces` | Library | The `IGame` interface that every game implements |
| `SnakeGame` | Library | Snake |
| `PongGame` | Library | Pong |
| `SkyDropGame` | Library | SkyDrop |
| `MoonDropGame` | Library | MoonDrop |
| `EchoGame` | Library | Echo |
| `GloupGame` | Library | Gloup |

The two launchers share the same code. The only difference is that the ESP32 one calls `Pico32Board.Configure()` at the
start of `Main`: [Pico32Board.cs](PicoCalcGamesEsp32/Pico32Board.cs) routes the pins of the board and gives the pin
numbers to the drivers. See [docs/esp32-s3.md](../../docs/esp32-s3.md).

## Build and run

1. Flash nanoFramework on your board. On a Pico or Pico 2, use CLR 1.18.0.96 or later (needed for the sound). On the
   ESP32-S3-Pico, use the `ESP32_S3_QUAD` firmware. See [Firmware](../../README.md#firmware).
2. Open the solution and restore the NuGet packages. The drivers used are `PicoCalcNano.Display` 0.6.0,
   `PicoCalcNano.Keyboard` 0.2.0 and `PicoCalcNano.Sound` 0.4.0.
3. Set the launcher that matches your board as the startup project: `PicoCalcGames` or `PicoCalcGamesEsp32`.
4. Deploy.

In the menu, choose a game with **Up** / **Down** and press **Enter**.

## Snake

Eat the food to reach the target of the level, without hitting a wall, the border or yourself.

<img src="../../images/snake.png" title="" alt="Snake" data-align="center" width="600">

| Key | Action |
|---|---|
| Arrows | Change direction |
| Esc | Quit to the menu |
| Y / N | After a game over: new game, or back to the menu |

- The header shows the score, the level (`L`), the number of items still to eat (`T`) and a health bar.
- Health goes down with time and is refilled each time you eat. A tick warns you when it is low; at zero the game is
  over.
- The snake grows after eating.
- There are 10 levels, with more and more walls, a higher target and health that drops faster.

## Pong

You (left paddle, cyan) play against the CPU (right paddle, yellow). The first to 7 points wins.

<img src="../../images/pong.png" title="" alt="Pong" data-align="center" width="600">

| Key | Action |
|---|---|
| Up / Down, or W / S | Move your paddle |
| Enter | Start, or play again |
| Esc | Quit to the menu |

The ball speeds up as the rally goes on, and the bounce angle depends on where it hits the paddle: the closer to the
edge, the steeper.

## SkyDrop

Move your boat to catch the jumpers before they fall into the sea. Each miss adds a shark fin on the right, and the third one ends the game. At 200 and 500 points, the misses are erased.

<img src="../../images/skydrop.png" title="" alt="SkyDrop" data-align="center" width="600">

| Key | Action |
|---|---|
| Left / Right | Move the boat |
| A / B | Start game A, or game B (a bit faster, and jumpers may get caught in the palm tree) |
| Enter | Start, or play again in the same mode |
| Esc | Quit to the menu |

The game speeds up and more jumpers appear as your score rises.

## MoonDrop

Bring your lander gently down on a pad. It needs both feet on the pad, the lander upright, and low speeds: `H` and `V`
in the header are green when they are low enough. Narrow pads are worth more, and a very soft landing earns a bonus.
Landing gives some fuel back, a crash costs some, and the game ends when the tank is empty.

<img src="../../images/moon_drop.png" title="" alt="MoonDrop" data-align="center" width="600">

| Key | Action |
|---|---|
| Left / Right | Rotate the lander (15 degrees a step) |
| Up | Thrust |
| Enter | Start, or go on |
| Esc | Quit to the menu |

The gravity gets a little stronger after each landing. The screen wraps around on the left and right sides.

## Echo

A memory game. Four colored pads light up one after the other, each with its own note: watch the sequence, then repeat
it with the arrow keys. The pads are laid out like the arrow keys (red = Up, green = Left, blue = Right, yellow = Down).
Each round adds one step, and the sequence plays faster after 5 and after 13 steps.

<img src="../../images/echo.jpeg" title="" alt="Echo" data-align="center" width="600">

As in the original game, there are four levels, where the sequence to repeat is 8, 14, 20 or 31 steps long. You have
5 seconds to press each key. One mistake, or a key that comes too late, ends the game: the pad you should have pressed
blinks three times, with a beep each time. The center of the screen always shows the length of the sequence in progress
(grey while the computer plays it, green when it is your turn), and the top corners show the level and the best score of
the level since the board was started.

| Key | Action |
|---|---|
| Up / Left / Right / Down | Play the pads |
| Left / Right (title screen, or between two games) | Change the level |
| Enter | Start, or play again |
| Esc | Quit to the menu |

The four notes are the notes of a G# minor chord, chosen in the range where the PicoCalc speakers sound best.

## Gloup

A maze game. Guide Gloup through the maze and eat all the pellets, while four ghosts try to catch him. Each one hunts in
its own way:

- **Sticky** (red) goes straight for you.
- **Trappy** (pink) aims a few tiles ahead of you, to wait where you are going.
- **Tricky** (cyan) teams up with Sticky to catch you from the other side.
- **Scaredy** (orange) charges at you, then loses his nerve when he gets close.

<img src="../../images/gloup.png" title="" alt="Gloup" data-align="center" width="600">

From time to time the ghosts turn around and scatter to their corners: that is your chance to breathe. Eating takes a
little time, so a ghost can gain on you in a corridor full of pellets, but they are slowed down in the tunnel and you
are not.

A power pellet turns the tables: the ghosts turn blue and flee, and you can eat them for 200, 400, 800 then 1600 points.
They blink when the effect is about to end, and only their eyes go back to the house. A fruit appears below the house
after 70 and 170 pellets, for 9 seconds, and is worth 100 to 1000 points depending on the level. You start with three
lives and get one more at 10,000 points. The best score is kept while the board is on.

| Key | Action |
|---|---|
| Arrows | Move Gloup. A direction pressed early is remembered until the turn is possible |
| Enter | Start, or play again |
| M | Sound on / off |
| F1 / F2 | Slower / faster |
| F3 | Frames per second, and where the frame time goes |
| F4 | Show the tile each ghost is aiming at |
| Esc | Quit to the menu |

Turn on F4 and watch the ghosts for a while: each personality is only a different way of choosing a target tile, in a few
lines of code (see `GetTarget` in [GloupGame/Game.cs](GloupGame/Game.cs)).

## Add a game

1. Add a nanoFramework class library to the solution, with a reference to `GameInterfaces` and the NuGet packages it
   needs.
2. Implement `IGame`:

   ```csharp
   using GameInterfaces;
   using PicoCalcNano;

   namespace MyGame
   {
       public class Game : IGame
       {
           public void Run(PicoCalcDisplay display, PicoCalcKeyboard keyboard, PicoCalcSound sound)
           {
               // Play here. Return to go back to the menu.
           }
       }
   }
   ```

3. Reference the library in both launchers.
4. In each `Program.cs`, put the name of the game in the `_games` array and add the matching `case` that creates it.

The launcher owns the display, the keyboard and the sound, and lends them to the game: do not create or dispose them in
a game. Before `Run` returns, unsubscribe from the keyboard events and stop your timers and threads, otherwise they keep
running in the menu. A `try` / `finally` block is a good place for that, see [PongGame/Game.cs](PongGame/Game.cs).

## License

Apache License 2.0, like the rest of the repository: see [LICENSE](../../LICENSE).
