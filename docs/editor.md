# Editor (`PicoCalcEditor`)

A full-screen text editor that a program can call, to edit a text on the PicoCalc: a configuration, a note, a script.
`Edit()` takes over the screen, lets the user type, and returns the result. The program decides what the other keys do:
a callback can be attached to any key (F1 = Save, F2 = Load...), and it can read and change the text, ask a question
in the status bar, or close the editor, all without leaving it.

- Source file: `PicoCalcEditor.cs`
- Depends on the [console](console.md) (`PicoCalcConsole`): it draws on the console screen and reads the keys through
  `ReadKey()`, and on the [keyboard](keyboard.md) driver for the key codes (`PicoCalcKeys`, `PicoCalcKeyEventArgs`).
  Add their source files, or their packages
- NuGet packages: `PicoCalcNano.Console` and `PicoCalcNano.Keyboard`, plus
  `nanoFramework.System.Text` (`StringBuilder`)

The editor does not read or write files: loading and saving are done by your callbacks (for instance with
`PicoCalcFat.ReadAllText` and `WriteAllText`). This way it can edit any text, wherever it comes from.

## Quick start

```csharp
var console = new PicoCalcConsole();
console.Start();

var editor = new PicoCalcEditor(console);
editor.SetKey(PicoCalcKeys.F1, "Save", OnSave);

string text = editor.Edit("Hello\nworld");   // Esc ends the editing and returns the text
console.WriteLine("You typed " + text.Length + " characters");

static void OnSave(PicoCalcEditor editor)
{
    // write editor.Text to a file here
    editor.Modified = false;
    editor.Message("Saved");
}
```

While `Edit()` runs, the screen looks like this: the text on 19 rows, then a status bar. The bar shows the help of the
keys you attached on the left (`F1 Save`), the position on the right (`L12 C5`), and a `*` when the text was modified.

## API

### Editing

| Member | Description |
|---|---|
| `PicoCalcEditor(PicoCalcConsole console)` | Creates an editor that uses the screen and the keyboard of a **started** console |
| `Edit(string initialText)` | Sets the text (`null` = empty) and edits it. Returns the text when the editing ends, or `null` if a callback called `Close(false)` |
| `Edit()` | Edits the current `Text` (the cursor is where it was left) |
| `Text` | The whole text, lines separated by `'\n'`. Setting it replaces the text, puts the cursor at the start and clears `Modified` |
| `Modified` | `true` once the text was changed. Set it to `false` yourself after a save |
| `LineCount`, `CursorLine`, `CursorColumn` | Number of lines, position of the cursor (0-based) |
| `GetLine(int index)` | The text of a line |
| `MoveTo(line, column)` | Moves the cursor (values beyond the text are brought back inside it) |
| `Insert(string text)` | Inserts a text at the cursor, which ends up after it. The text may contain several lines |
| `MaxLength` | Size limit of the text in characters (default 16384). Typing stops when it is reached |
| `TabSize` | Width of a tab stop for the Tab key (default 4) |
| `IsEditing` | `true` while `Edit()` runs |

### Keys and callbacks

| Member | Description |
|---|---|
| `SetKey(byte code, string label, PicoCalcEditorKeyHandler handler)` | Attaches a callback to a key without Ctrl: a function key (`PicoCalcKeys.F1`...), Esc, Enter... `label` is the name shown in the status bar (`null` shows nothing). A `null` handler removes the binding |
| `SetCtrlKey(char letter, string label, PicoCalcEditorKeyHandler handler)` | Same for Ctrl + a letter: `SetCtrlKey('s', "Save", OnSave)` |
| `ClearKeys()` | Removes all the bindings |

The callback is a `void MyHandler(PicoCalcEditor editor)`. It runs on the thread that called `Edit()`, so it can take its
time (open a file, ask something): the editor waits, then redraws the whole screen when the callback returns.
An exception thrown by a callback does not end the editor: its message is shown in the status bar.

A key with a callback never does its usual job, so **every key can be reassigned**, Esc included (see the example
below to ask before leaving).

The function keys are `F1` to `F5` on the keys themselves, and `F6` to `F10` with Shift (see the
[keyboard doc](keyboard.md)).

### Inside a callback

| Member | Description |
|---|---|
| `Prompt(string label, string initial)` | Asks for a line of text in the status bar (Left, Right, Home, End, Backspace, Delete). Returns the text when Enter is pressed, `null` if Esc is pressed. Typical use: a file name |
| `Confirm(string question)` | Asks a yes/no question in the status bar: Y gives `true`, N or Esc gives `false` |
| `Message(string text)` | Shows a message in the status bar until the next key press |
| `Close(bool accept)` | Ends `Edit()`: with `true` it returns the text, with `false` it returns `null` |
| `Text`, `Insert`, `MoveTo`... | Change the text: load a file, insert a date, go to a line |

`Prompt` and `Confirm` can only be used while `Edit()` runs (a callback is the place); outside, they throw an
`InvalidOperationException`.

### Keys that are built in

| Key | Action |
|---|---|
| Arrows | Move the cursor. Left and Right go from one line to the next |
| Home, End | Start and end of the line (`Shift+Tab` and `Shift+Del` on the PicoCalc) |
| Ctrl+Left, Ctrl+Right | Start and end of the line (easier to type than Home and End) |
| Ctrl+Up, Ctrl+Down | One page up or down |
| Ctrl+Home, Ctrl+End | Start and end of the text |
| Backspace, Delete | Erase. At the start or the end of a line, they join it to the previous or the next one |
| Enter | Splits the line |
| Tab | Types spaces up to the next tab stop |
| Ctrl+K | Deletes the line |
| Esc | Ends the editing and returns the text |

## Example: load and save a file

```csharp
static PicoCalcFat _fat;
static string _path = "/NOTES.TXT";

static void Main()
{
    var console = new PicoCalcConsole();
    console.Start();

    // ... init the SD card and mount _fat (PicoCalcSdCard, PicoCalcFat) ...

    var editor = new PicoCalcEditor(console);
    editor.SetKey(PicoCalcKeys.F1, "Save", OnSave);
    editor.SetKey(PicoCalcKeys.F2, "Load", OnLoad);
    editor.SetKey(PicoCalcKeys.Esc, null, OnQuit);        // ask before leaving

    editor.Edit("");
    console.WriteLine("Bye");
    Thread.Sleep(Timeout.Infinite);   // see the note below
}

static void OnSave(PicoCalcEditor editor)
{
    string name = editor.Prompt("Save as:", _path);
    if (name == null) return;                              // Esc: cancelled

    if (!_fat.WriteAllText(name, editor.Text))
    {
        editor.Message("Write error");
        return;
    }

    _path = name;
    editor.Modified = false;
    editor.Message("Saved");
}

static void OnLoad(PicoCalcEditor editor)
{
    string name = editor.Prompt("Load:", _path);
    if (name == null) return;

    string text = _fat.ReadAllText(name);
    if (text == null) { editor.Message("Cannot read the file"); return; }

    _path = name;
    editor.Text = text;                                    // this also clears Modified
}

static void OnQuit(PicoCalcEditor editor)
{
    if (!editor.Modified || editor.Confirm("Quit without saving?"))
    {
        editor.Close(true);
    }
}
```

The SD card driver uses 8.3 file names, so `/NOTES.TXT` is a valid path.

## Notes and limits

- **End of the program:** when `Main()` returns, the application stops and so does the screen refresh of the console:
  what the program wrote last (the `"Bye"` of the example) is never drawn. If something must stay on the screen,
  finish `Main()` with `Thread.Sleep(Timeout.Infinite);`.
- **The editor owns the screen.** While `Edit()` runs, do not write to the console and do not read its keys from
  another thread. When it ends, the screen is cleared and the console colors and cursor are put back as they were: the
  program has to redraw what it needs.
- **Colors:** the editor uses the `Foreground` and `Background` that the console has when `Edit()` starts, and draws the
  status bar and the cursor in the same colors reversed. The cursor is drawn by the editor (a reversed character, which
  does not blink); the console cursor is hidden while editing.
- **Long lines** scroll horizontally, a few columns at a time. The text can be longer than the screen in both directions.
- **Line ends:** text set by the program may use `"\r\n"`, the `'\r'` is dropped. `Text` always gives back `'\n'`.
  Add the `'\r'` yourself if the file must have Windows line ends.
- **Tabs:** a tab character in the text is shown as one space, and counted as one character. The Tab key types spaces.
- **Characters:** the keyboard types the characters U+0020 to U+007E. Other characters of a loaded text are drawn if the
  font has them (see the [console doc](console.md)); control characters are ignored by the screen.
- **Memory:** every line is a string, and `Text` builds a copy of the whole text, so a text of `n` characters needs about
  `4 n` bytes while you read `Text`. `MaxLength` (16384 by default) keeps a margin on the RP2040; raise it on the
  RP2350 if you need more.
- **Speed:** only the rows that changed are drawn again (the line of the cursor for ordinary typing); scrolling
  redraws the whole screen.
- **Break:** Shift+Esc and Ctrl+C do nothing in the editor, but the console still raises `BreakPressed` for them.
