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

// PicoCalcEditor - a full-screen text editor that a program can call, built on PicoCalcConsole (.NET nanoFramework).
//
// Edit() takes over the screen of the console, lets the user edit a text, and returns the result. The program decides
// what the other keys do: SetKey / SetCtrlKey attach a callback to a key (F1 = Save, F2 = Load...), and the callback
// can read and change the text, ask a question in the status bar (Prompt, Confirm) or close the editor.
//
//     var console = new PicoCalcConsole();
//     console.Start();
//
//     var editor = new PicoCalcEditor(console);
//     editor.SetKey(PicoCalcKeys.F1, "Save", OnSave);
//     string text = editor.Edit("Hello\nworld");     // Esc ends the editing
//
//     static void OnSave(PicoCalcEditor editor)
//     {
//         string name = editor.Prompt("Save as:", "NOTES.TXT");
//         if (name != null) { /* write editor.Text to the file */ editor.Modified = false; editor.Message("Saved"); }
//     }
//
// Screen: the text uses all rows but the last one, the last row is the status bar (message or key help on the left,
// line and column on the right, "*" when the text was modified). Long lines scroll horizontally.
// Keys: arrows, Home, End (Shift+Del on the PicoCalc), Backspace, Delete, Enter, Tab (spaces).
//       Ctrl+Left / Ctrl+Right = start / end of the line, Ctrl+Up / Ctrl+Down = page up / down,
//       Ctrl+Home / Ctrl+End = start / end of the text, Ctrl+K = delete the line, Esc = end the editing.
// A key with a callback (SetKey / SetCtrlKey) never does its usual job, so every key above can be reassigned.
//
// The text uses '\n' between the lines. Text set by the program may use "\r\n": the '\r' is dropped. A tab in the text
// is shown as one space (the Tab key types spaces).
//
// NuGet packages needed: PicoCalcNano.Console (it brings PicoCalcNano.Keyboard and PicoCalcNano.Display).
//
// While Edit() runs, the program must not write to the console (the editor owns the screen) and must not read its keys.
// When it ends, the screen is cleared and the console colors and cursor are put back as they were.

using System;
using System.Collections;
using System.Text;

namespace PicoCalcNano
{
    /// <summary>Code attached to a key of the editor (see PicoCalcEditor.SetKey). It runs on the thread that called Edit().</summary>
    public delegate void PicoCalcEditorKeyHandler(PicoCalcEditor editor);

    public class PicoCalcEditor
    {
        private const int KeyCtrl = 0x100;
        private const int KeyAlt = 0x200;

        private class Binding
        {
            public int Key;
            public string Label;
            public PicoCalcEditorKeyHandler Handler;
        }

        private readonly PicoCalcConsole _console;
        private readonly ArrayList _lines = new ArrayList();     // strings, always at least one
        private readonly ArrayList _bindings = new ArrayList();
        private readonly string _blank;                          // Columns spaces

        private bool _editing;
        private bool _closeRequested;
        private bool _accepted;

        private int _length;          // characters in the text, the '\n' between lines included
        private int _line;            // cursor line (0-based)
        private int _col;             // cursor column (0-based)
        private int _wantCol;         // column to come back to when moving up or down through short lines
        private int _top;             // first line shown
        private int _left;            // first column shown

        private bool _fullRedraw = true;
        private bool[] _dirtyRows;
        private string _message;
        private string _help;         // key help for the status bar, built from the bindings

        private int _fg, _bg;         // text colors (palette indexes), taken from the console when Edit() starts
        private bool _inverse;

        private int _maxLength = 16384;
        private int _tabSize = 4;

        /// <summary>Creates an editor that uses the screen and the keyboard of a started console.</summary>
        public PicoCalcEditor(PicoCalcConsole console)
        {
            if (console == null)
            {
                throw new ArgumentNullException();
            }

            _console = console;
            _lines.Add("");
            _dirtyRows = new bool[console.Rows];

            StringBuilder blank = new StringBuilder();
            for (int i = 0; i < console.Columns; i++)
            {
                blank.Append(' ');
            }

            _blank = blank.ToString();
        }

        // ---------------------------------------------------------------- Properties

        /// <summary>
        /// The whole text, lines separated by '\n'. Setting it (before Edit() or from a callback, for instance to
        /// load a file) replaces the text, puts the cursor at the start and clears Modified.
        /// </summary>
        public string Text
        {
            get
            {
                if (_lines.Count == 1)
                {
                    return (string)_lines[0];
                }

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < _lines.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append('\n');
                    }

                    sb.Append((string)_lines[i]);
                }

                return sb.ToString();
            }
            set
            {
                _lines.Clear();
                ArrayList parts = SplitLines(value == null ? "" : value);
                for (int i = 0; i < parts.Count; i++)
                {
                    _lines.Add(parts[i]);
                }

                _line = 0;
                _col = 0;
                _wantCol = 0;
                _top = 0;
                _left = 0;
                _length = CountLength();
                Modified = false;
                _fullRedraw = true;
            }
        }

        /// <summary>True if the text was changed since it was set or since the program set this to false (after a save).</summary>
        public bool Modified { get; set; }

        /// <summary>Number of lines (at least 1).</summary>
        public int LineCount { get { return _lines.Count; } }

        /// <summary>Line of the cursor, 0-based.</summary>
        public int CursorLine { get { return _line; } }

        /// <summary>Column of the cursor, 0-based.</summary>
        public int CursorColumn { get { return _col; } }

        /// <summary>Maximum size of the text in characters (default 16384): typing stops when it is reached.
        /// Memory is limited on the Pico, keep a margin for Text, which makes a copy.</summary>
        public int MaxLength
        {
            get { return _maxLength; }
            set { _maxLength = value; }
        }

        /// <summary>Number of spaces of a tab stop for the Tab key (default 4).</summary>
        public int TabSize
        {
            get { return _tabSize; }
            set { _tabSize = value < 1 ? 1 : value; }
        }

        /// <summary>True while Edit() is running.</summary>
        public bool IsEditing { get { return _editing; } }

        // ---------------------------------------------------------------- Keys with code

        /// <summary>
        /// Attaches code to a key, without Ctrl (a function key such as PicoCalcKeys.F1, Esc, Enter...; a letter
        /// code is also accepted). It replaces the usual job of that key. <paramref name="label"/> is shown in the
        /// status bar as "F1 Save"; null shows nothing. A null handler removes the binding.
        /// </summary>
        public void SetKey(byte code, string label, PicoCalcEditorKeyHandler handler)
        {
            SetBinding(code, label, handler);
        }

        /// <summary>Same as SetKey, for Ctrl + a letter (Ctrl+S: SetCtrlKey('s', "Save", handler)).</summary>
        public void SetCtrlKey(char letter, string label, PicoCalcEditorKeyHandler handler)
        {
            if (letter >= 'A' && letter <= 'Z')
            {
                letter = (char)(letter + 32);
            }

            SetBinding(KeyCtrl | letter, label, handler);
        }

        /// <summary>Removes all the bindings (Esc ends the editing again).</summary>
        public void ClearKeys()
        {
            _bindings.Clear();
            _help = null;
        }

        private void SetBinding(int key, string label, PicoCalcEditorKeyHandler handler)
        {
            _help = null;

            for (int i = 0; i < _bindings.Count; i++)
            {
                Binding existing = (Binding)_bindings[i];
                if (existing.Key == key)
                {
                    if (handler == null)
                    {
                        _bindings.RemoveAt(i);
                    }
                    else
                    {
                        existing.Label = label;
                        existing.Handler = handler;
                    }

                    return;
                }
            }

            if (handler != null)
            {
                Binding b = new Binding();
                b.Key = key;
                b.Label = label;
                b.Handler = handler;
                _bindings.Add(b);
            }
        }

        private Binding FindBinding(int key)
        {
            for (int i = 0; i < _bindings.Count; i++)
            {
                Binding b = (Binding)_bindings[i];
                if (b.Key == key)
                {
                    return b;
                }
            }

            return null;
        }

        // ---------------------------------------------------------------- Editing from the program (callbacks)

        /// <summary>The text of a line (0 to LineCount - 1).</summary>
        public string GetLine(int index)
        {
            if (index < 0 || index >= _lines.Count)
            {
                throw new ArgumentOutOfRangeException();
            }

            return (string)_lines[index];
        }

        /// <summary>Moves the cursor (values beyond the text are brought back inside it).</summary>
        public void MoveTo(int line, int column)
        {
            if (line < 0) line = 0;
            if (line >= _lines.Count) line = _lines.Count - 1;

            int length = ((string)_lines[line]).Length;
            if (column < 0) column = 0;
            if (column > length) column = length;

            _line = line;
            _col = column;
            _wantCol = column;
            _fullRedraw = true;
        }

        /// <summary>Inserts a text at the cursor (it may contain several lines) and puts the cursor after it.</summary>
        public void Insert(string text)
        {
            if (text == null || text.Length == 0)
            {
                return;
            }

            if (_length + text.Length > _maxLength)
            {
                _message = "Text too long";
                return;
            }

            ArrayList parts = SplitLines(text);
            string line = (string)_lines[_line];
            string head = line.Substring(0, _col);
            string tail = line.Substring(_col);

            if (parts.Count == 1)
            {
                string only = (string)parts[0];
                _lines[_line] = head + only + tail;
                _col += only.Length;
                _length += only.Length;
            }
            else
            {
                _lines[_line] = head + (string)parts[0];

                for (int i = 1; i < parts.Count - 1; i++)
                {
                    _lines.Insert(_line + i, parts[i]);
                }

                string last = (string)parts[parts.Count - 1];
                _lines.Insert(_line + parts.Count - 1, last + tail);

                _line += parts.Count - 1;
                _col = last.Length;
                _length = CountLength();
            }

            _wantCol = _col;
            Modified = true;
            _fullRedraw = true;
        }

        /// <summary>Shows a message in the status bar until the next key press.</summary>
        public void Message(string text)
        {
            _message = text;

            if (_editing)
            {
                DrawBar();
            }
        }

        /// <summary>Ends Edit() (call it from a callback). With accept = true Edit() returns the text, with false it returns null.</summary>
        public void Close(bool accept)
        {
            _closeRequested = true;
            _accepted = accept;
        }

        /// <summary>
        /// Asks for a line of text in the status bar (Left, Right, Home, End, Backspace, Delete). Returns the text
        /// when Enter is pressed, null if Esc is pressed. Only while Edit() is running (call it from a callback).
        /// </summary>
        public string Prompt(string label, string initial)
        {
            CheckEditing();

            string text = initial == null ? "" : initial;
            int index = text.Length;
            string caption = (label == null ? "" : label) + " ";
            int width = _console.Columns - 1;

            if (caption.Length > width / 2)
            {
                caption = caption.Substring(0, width / 2);
            }

            int room = width - caption.Length;   // size of the input field
            int left = 0;

            while (true)
            {
                if (index < left)
                {
                    left = index;
                }

                if (index > left + room - 1)
                {
                    left = index - room + 1;
                }

                DrawPrompt(caption, text, index, left, room);

                PicoCalcKeyEventArgs e = _console.ReadKey();
                int code = e.Code;

                if (code == PicoCalcKeys.Enter)
                {
                    return text;
                }
                else if (code == PicoCalcKeys.Esc || code == PicoCalcKeys.Break || (e.Ctrl && (code == 'c' || code == 'C')))
                {
                    return null;
                }
                else if (code == PicoCalcKeys.Left)
                {
                    if (index > 0) index--;
                }
                else if (code == PicoCalcKeys.Right)
                {
                    if (index < text.Length) index++;
                }
                else if (code == PicoCalcKeys.Home)
                {
                    index = 0;
                }
                else if (code == PicoCalcKeys.End)
                {
                    index = text.Length;
                }
                else if (code == PicoCalcKeys.Backspace)
                {
                    if (index > 0)
                    {
                        text = text.Substring(0, index - 1) + text.Substring(index);
                        index--;
                    }
                }
                else if (code == PicoCalcKeys.Delete)
                {
                    if (index < text.Length)
                    {
                        text = text.Substring(0, index) + text.Substring(index + 1);
                    }
                }
                else if (e.HasChar && e.Char >= ' ' && !e.Ctrl && !e.Alt)
                {
                    if (text.Length < 200)
                    {
                        text = text.Substring(0, index) + e.Char.ToString() + text.Substring(index);
                        index++;
                    }
                }
            }
        }

        /// <summary>Asks a yes/no question in the status bar: Y = true, N or Esc = false. Only while Edit() is running.</summary>
        public bool Confirm(string question)
        {
            CheckEditing();

            string text = (question == null ? "" : question) + " (Y/N)";
            int width = _console.Columns - 1;
            if (text.Length > width)
            {
                text = text.Substring(0, width);
            }

            SetInverse(true);
            _console.SetCursor(0, _console.Rows - 1);
            _console.Write(text + _blank.Substring(0, width - text.Length));
            SetInverse(false);

            while (true)
            {
                PicoCalcKeyEventArgs e = _console.ReadKey();

                if (e.Code == 'y' || e.Code == 'Y')
                {
                    return true;
                }

                if (e.Code == 'n' || e.Code == 'N' || e.Code == PicoCalcKeys.Esc)
                {
                    return false;
                }
            }
        }

        private void CheckEditing()
        {
            if (!_editing)
            {
                throw new InvalidOperationException();
            }
        }

        // ---------------------------------------------------------------- Edit

        /// <summary>Edits a text (null = empty), see Text. Returns the text, or null if a callback called Close(false).</summary>
        public string Edit(string initialText)
        {
            Text = initialText;
            return Edit();
        }

        /// <summary>
        /// Edits the current text (see Text) until Esc is pressed (or a callback calls Close). Returns the text,
        /// or null if a callback called Close(false). The caller can look at Modified to know if it changed.
        /// </summary>
        public string Edit()
        {
            if (_editing)
            {
                throw new InvalidOperationException();
            }

            _editing = true;
            _closeRequested = false;
            _accepted = true;
            _message = null;

            int savedForeground = _console.Foreground;
            int savedBackground = _console.Background;
            bool savedCursor = _console.CursorVisible;

            try
            {
                _fg = savedForeground;
                _bg = savedBackground;
                ResetColors();

                _console.CursorVisible = false;   // the editor draws its own cursor
                _console.ClearKeys();

                _fullRedraw = true;
                Redraw();

                while (!_closeRequested)
                {
                    PicoCalcKeyEventArgs e = _console.ReadKey();

                    _message = null;
                    int previousLine = _line;

                    HandleKey(e);

                    if (_closeRequested)
                    {
                        break;
                    }

                    MarkRow(previousLine);
                    MarkRow(_line);
                    Redraw();
                }
            }
            finally
            {
                _console.Foreground = savedForeground;
                _console.Background = savedBackground;
                _console.CursorVisible = savedCursor;
                _console.Clear();
                _editing = false;
            }

            return _accepted ? Text : null;
        }

        // ---------------------------------------------------------------- Keys

        private void HandleKey(PicoCalcKeyEventArgs e)
        {
            int code = e.Code;

            if ((e.Ctrl || e.Alt) && code >= 'A' && code <= 'Z')
            {
                code += 32;   // Ctrl+Shift+S is Ctrl+S
            }

            int key = code;
            if (e.Ctrl) key |= KeyCtrl;
            if (e.Alt) key |= KeyAlt;

            Binding binding = FindBinding(key);
            if (binding != null)
            {
                RunHandler(binding);
                return;
            }

            if (e.Ctrl)
            {
                if (code == PicoCalcKeys.Left) { _col = 0; _wantCol = 0; }
                else if (code == PicoCalcKeys.Right) { _col = LineLength(_line); _wantCol = _col; }
                else if (code == PicoCalcKeys.Up) { Page(-1); }
                else if (code == PicoCalcKeys.Down) { Page(1); }
                else if (code == PicoCalcKeys.Home) { _line = 0; _col = 0; _wantCol = 0; }
                else if (code == PicoCalcKeys.End) { _line = _lines.Count - 1; _col = LineLength(_line); _wantCol = _col; }
                else if (code == 'k') { DeleteLine(); }

                return;
            }

            if (code == PicoCalcKeys.Esc)
            {
                Close(true);
            }
            else if (code == PicoCalcKeys.Enter)
            {
                SplitLine();
            }
            else if (code == PicoCalcKeys.Left)
            {
                if (_col > 0)
                {
                    _col--;
                }
                else if (_line > 0)
                {
                    _line--;
                    _col = LineLength(_line);
                }

                _wantCol = _col;
            }
            else if (code == PicoCalcKeys.Right)
            {
                if (_col < LineLength(_line))
                {
                    _col++;
                }
                else if (_line < _lines.Count - 1)
                {
                    _line++;
                    _col = 0;
                }

                _wantCol = _col;
            }
            else if (code == PicoCalcKeys.Up)
            {
                if (_line > 0)
                {
                    _line--;
                    _col = ClampColumn();
                }
            }
            else if (code == PicoCalcKeys.Down)
            {
                if (_line < _lines.Count - 1)
                {
                    _line++;
                    _col = ClampColumn();
                }
            }
            else if (code == PicoCalcKeys.Home)
            {
                _col = 0;
                _wantCol = 0;
            }
            else if (code == PicoCalcKeys.End)
            {
                _col = LineLength(_line);
                _wantCol = _col;
            }
            else if (code == PicoCalcKeys.Backspace)
            {
                Backspace();
            }
            else if (code == PicoCalcKeys.Delete)
            {
                DeleteChar();
            }
            else if (code == PicoCalcKeys.Tab)
            {
                int spaces = _tabSize - (_col % _tabSize);
                InsertText(_blank.Substring(0, spaces > _blank.Length ? _blank.Length : spaces));
            }
            else if (e.HasChar && e.Char >= ' ' && !e.Alt)
            {
                InsertText(e.Char.ToString());
            }
        }

        private void RunHandler(Binding binding)
        {
            try
            {
                binding.Handler(this);
            }
            catch (Exception ex)
            {
                _message = "Error: " + ex.Message;
            }

            // The callback may have used the console, changed its colors or replaced the text
            if (_editing && !_closeRequested)
            {
                _console.CursorVisible = false;
                ResetColors();
                _fullRedraw = true;
            }
        }

        // ---------------------------------------------------------------- Changes of the text


        // Math.Min avoided to spare the System.Math reference
        private int ClampColumn()
        {
            int len = LineLength(_line);
            return _wantCol < len ? _wantCol : len;
        }

        private int LineLength(int line)
        {
            return ((string)_lines[line]).Length;
        }

        // Types some characters at the cursor, on the current line.
        private void InsertText(string text)
        {
            if (_length + text.Length > _maxLength)
            {
                _message = "Text too long";
                return;
            }

            string line = (string)_lines[_line];
            _lines[_line] = line.Substring(0, _col) + text + line.Substring(_col);
            _col += text.Length;
            _wantCol = _col;
            _length += text.Length;
            Modified = true;
        }

        private void SplitLine()
        {
            if (_length + 1 > _maxLength)
            {
                _message = "Text too long";
                return;
            }

            string line = (string)_lines[_line];
            _lines[_line] = line.Substring(0, _col);
            _lines.Insert(_line + 1, line.Substring(_col));
            _line++;
            _col = 0;
            _wantCol = 0;
            _length++;
            Modified = true;
            _fullRedraw = true;
        }

        private void Backspace()
        {
            if (_col > 0)
            {
                string line = (string)_lines[_line];
                _lines[_line] = line.Substring(0, _col - 1) + line.Substring(_col);
                _col--;
                _length--;
            }
            else if (_line > 0)
            {
                string previous = (string)_lines[_line - 1];
                string line = (string)_lines[_line];
                _lines[_line - 1] = previous + line;
                _lines.RemoveAt(_line);
                _line--;
                _col = previous.Length;
                _length--;
                _fullRedraw = true;
            }
            else
            {
                return;
            }

            _wantCol = _col;
            Modified = true;
        }

        private void DeleteChar()
        {
            string line = (string)_lines[_line];

            if (_col < line.Length)
            {
                _lines[_line] = line.Substring(0, _col) + line.Substring(_col + 1);
                _length--;
            }
            else if (_line < _lines.Count - 1)
            {
                _lines[_line] = line + (string)_lines[_line + 1];
                _lines.RemoveAt(_line + 1);
                _length--;
                _fullRedraw = true;
            }
            else
            {
                return;
            }

            Modified = true;
        }

        private void DeleteLine()
        {
            if (_lines.Count == 1)
            {
                _length = 0;
                _lines[0] = "";
            }
            else
            {
                _length -= LineLength(_line) + 1;
                _lines.RemoveAt(_line);

                if (_line >= _lines.Count)
                {
                    _line = _lines.Count - 1;
                }
            }

            _col = ClampColumn();
            Modified = true;
            _fullRedraw = true;
        }

        private void Page(int direction)
        {
            int step = TextRows - 1;
            if (step < 1)
            {
                step = 1;
            }

            int last = _lines.Count - 1;

            _line += direction * step;
            if (_line < 0) _line = 0;
            if (_line > last) _line = last;

            int maxTop = _lines.Count - TextRows;
            if (maxTop < 0) maxTop = 0;

            _top += direction * step;
            if (_top < 0) _top = 0;
            if (_top > maxTop) _top = maxTop;

            _col = ClampColumn();
            _fullRedraw = true;
        }

        private int CountLength()
        {
            int total = _lines.Count - 1;
            for (int i = 0; i < _lines.Count; i++)
            {
                total += ((string)_lines[i]).Length;
            }

            return total;
        }

        // Cuts a text into lines at '\n'; a '\r' before the '\n' is dropped. At least one line.
        private static ArrayList SplitLines(string text)
        {
            ArrayList list = new ArrayList();
            int start = 0;

            while (true)
            {
                int end = text.IndexOf('\n', start);
                string line = end < 0 ? text.Substring(start) : text.Substring(start, end - start);

                if (line.Length > 0 && line[line.Length - 1] == '\r')
                {
                    line = line.Substring(0, line.Length - 1);
                }

                list.Add(line);

                if (end < 0)
                {
                    break;
                }

                start = end + 1;
            }

            return list;
        }

        // ---------------------------------------------------------------- Drawing

        private int TextRows { get { return _console.Rows - 1; } }

        private void ResetColors()
        {
            _console.Foreground = _fg;
            _console.Background = _bg;
            _inverse = false;
        }

        private void SetInverse(bool inverse)
        {
            if (inverse == _inverse)
            {
                return;
            }

            _console.Foreground = inverse ? _bg : _fg;
            _console.Background = inverse ? _fg : _bg;
            _inverse = inverse;
        }

        private void MarkRow(int line)
        {
            int row = line - _top;
            if (row >= 0 && row < _dirtyRows.Length)
            {
                _dirtyRows[row] = true;
            }
        }

        // Scrolls the view so that the cursor is visible, then draws what changed.
        private void Redraw()
        {
            int rows = TextRows;
            int columns = _console.Columns;

            if (_line < _top)
            {
                _top = _line;
                _fullRedraw = true;
            }
            else if (_line >= _top + rows)
            {
                _top = _line - rows + 1;
                _fullRedraw = true;
            }

            // Horizontal scrolling goes by steps, so that typing at the edge does not redraw everything each time
            if (_col < _left)
            {
                _left = _col > 8 ? _col - 8 : 0;
                _fullRedraw = true;
            }
            else if (_col >= _left + columns)
            {
                _left = _col - columns + 8;
                if (_left > _col) _left = _col;
                _fullRedraw = true;
            }

            for (int row = 0; row < rows; row++)
            {
                if (_fullRedraw || _dirtyRows[row])
                {
                    DrawRow(row);
                }

                _dirtyRows[row] = false;
            }

            _fullRedraw = false;
            DrawBar();
        }

        // The columns of a line that are in view, as exactly Columns characters.
        private string Visible(int lineIndex)
        {
            int columns = _console.Columns;

            if (lineIndex >= _lines.Count)
            {
                return _blank;
            }

            string line = (string)_lines[lineIndex];

            if (line.IndexOf('\t') >= 0)
            {
                // String.Replace does not exist in nanoFramework
                char[] chars = line.ToCharArray();
                for (int i = 0; i < chars.Length; i++)
                {
                    if (chars[i] == '\t')
                    {
                        chars[i] = ' ';
                    }
                }

                line = new string(chars);
            }

            if (line.Length <= _left)
            {
                return _blank;
            }

            string part = line.Substring(_left);
            if (part.Length >= columns)
            {
                return part.Substring(0, columns);
            }

            return part + _blank.Substring(0, columns - part.Length);
        }

        // Draws one text row. On the row of the cursor, the character under it is drawn in inverse colors.
        private void DrawRow(int row)
        {
            int lineIndex = _top + row;
            string visible = Visible(lineIndex);
            int columns = _console.Columns;

            SetInverse(false);
            _console.SetCursor(0, row);

            if (lineIndex != _line)
            {
                _console.Write(visible);
                return;
            }

            int cx = _col - _left;

            if (cx > 0)
            {
                _console.Write(visible.Substring(0, cx));
            }

            SetInverse(true);
            _console.Write(visible[cx]);
            SetInverse(false);

            if (cx < columns - 1)
            {
                _console.Write(visible.Substring(cx + 1));
            }
        }

        // The status bar: message or key help, then "L12 C5*". It never uses the last column of the last row,
        // because writing there would scroll the screen.
        private void DrawBar()
        {
            int width = _console.Columns - 1;
            string right = "L" + (_line + 1).ToString() + " C" + (_col + 1).ToString() + (Modified ? "*" : " ");
            int leftWidth = width - right.Length - 1;

            string left = _message != null ? _message : HelpText();
            if (left.Length > leftWidth)
            {
                left = left.Substring(0, leftWidth);
            }
            else
            {
                left = left + _blank.Substring(0, leftWidth - left.Length);
            }

            SetInverse(true);
            _console.SetCursor(0, _console.Rows - 1);
            _console.Write(left + " " + right);

            // Leave the normal colors set: the console refresh thread may wipe rows with the current background
            // between two redraws, and an inverse (white) background would paint white lines
            SetInverse(false);
        }

        private void DrawPrompt(string caption, string text, int index, int left, int room)
        {
            string field = left < text.Length ? text.Substring(left) : "";
            if (field.Length > room)
            {
                field = field.Substring(0, room);
            }
            else
            {
                field = field + _blank.Substring(0, room - field.Length);
            }

            int cx = index - left;

            SetInverse(true);
            _console.SetCursor(0, _console.Rows - 1);
            _console.Write(caption);

            SetInverse(false);
            if (cx > 0)
            {
                _console.Write(field.Substring(0, cx));
            }

            SetInverse(true);
            _console.Write(field[cx]);

            SetInverse(false);
            if (cx < room - 1)
            {
                _console.Write(field.Substring(cx + 1));
            }
        }

        // ---------------------------------------------------------------- Key help

        private string HelpText()
        {
            if (_help == null)
            {
                StringBuilder sb = new StringBuilder();

                for (int i = 0; i < _bindings.Count; i++)
                {
                    Binding b = (Binding)_bindings[i];
                    if (b.Label == null)
                    {
                        continue;
                    }

                    if (sb.Length > 0)
                    {
                        sb.Append(' ');
                    }

                    sb.Append(KeyName(b.Key));
                    sb.Append(' ');
                    sb.Append(b.Label);
                }

                _help = sb.ToString();
            }

            return _help;
        }

        private static string KeyName(int key)
        {
            int code = key & 0xFF;
            string name;

            if (code >= PicoCalcKeys.F1 && code <= PicoCalcKeys.F9)
            {
                name = "F" + (code - PicoCalcKeys.F1 + 1).ToString();
            }
            else if (code == PicoCalcKeys.F10) name = "F10";
            else if (code == PicoCalcKeys.Esc) name = "Esc";
            else if (code == PicoCalcKeys.Enter) name = "Enter";
            else if (code == PicoCalcKeys.Tab) name = "Tab";
            else if (code == PicoCalcKeys.Backspace) name = "Bksp";
            else if (code == PicoCalcKeys.Delete) name = "Del";
            else if (code == PicoCalcKeys.Insert) name = "Ins";
            else if (code == PicoCalcKeys.Home) name = "Home";
            else if (code == PicoCalcKeys.End) name = "End";
            else if (code == PicoCalcKeys.Up) name = "Up";
            else if (code == PicoCalcKeys.Down) name = "Down";
            else if (code == PicoCalcKeys.Left) name = "Left";
            else if (code == PicoCalcKeys.Right) name = "Right";
            else if (code >= ' ' && code < 0x7F)
            {
                char c = (char)code;
                if (c >= 'a' && c <= 'z')
                {
                    c = (char)(c - 32);
                }

                name = c.ToString();
            }
            else
            {
                name = "#" + code.ToString();
            }

            if ((key & KeyCtrl) != 0)
            {
                name = "^" + name;
            }

            if ((key & KeyAlt) != 0)
            {
                name = "Alt-" + name;
            }

            return name;
        }
    }
}
