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

// Editor demo (package PicoCalcNano.Editor): the full-screen text editor, with keys that run our own code. F1 saves
// the text to the SD card, F2 loads a file, Esc goes back to the menu (after a confirmation if the text was modified).
// Without a card the editor still works, only Save and Load are not available. PicoCalcEditor works on a
// PicoCalcConsole, which creates and owns its own display and keyboard, so this demo does not use the Ui class.

using PicoCalcNano;

namespace PicoCalcDemo
{
    public static class DemoEditor
    {
        private const string Welcome =
            "PicoCalcNano editor demo\n" +
            "\n" +
            "Type here, move with the arrows.\n" +
            "\n" +
            "F1   save to the SD card\n" +
            "F2   load a file\n" +
            "Esc  back to the menu";

        private static PicoCalcFat _fat;        // null when there is no usable card
        private static string _cardError;
        private static string _path = "/NOTES.TXT";    // 8.3 file names only

        public static void Run()
        {
            PicoCalcConsole console = new PicoCalcConsole();
            PicoCalcSdCard sd = null;

            try
            {
                console.Start();
                console.WriteLine("Looking for an SD card...");

                sd = new PicoCalcSdCard();
                MountCard(sd);

                PicoCalcEditor editor = new PicoCalcEditor(console);
                editor.SetKey(PicoCalcKeys.F1, "Save", OnSave);
                editor.SetKey(PicoCalcKeys.F2, "Load", OnLoad);
                editor.SetKey(PicoCalcKeys.Esc, "Quit", OnQuit);

                editor.Edit(Welcome);
            }
            finally
            {
                _fat = null;

                if (sd != null)
                {
                    sd.Dispose();
                }

                console.Dispose();
            }
        }

        private static void MountCard(PicoCalcSdCard sd)
        {
            _fat = null;

            if (!sd.Init())
            {
                _cardError = "No card: " + sd.ErrorMessage;
                return;
            }

            PicoCalcFat fat = new PicoCalcFat(sd);
            if (!fat.Mount())
            {
                _cardError = "Mount failed: " + fat.ErrorMessage;
                return;
            }

            _fat = fat;
        }

        private static void OnSave(PicoCalcEditor editor)
        {
            if (_fat == null)
            {
                editor.Message(_cardError);
                return;
            }

            string name = editor.Prompt("Save as:", _path);
            if (name == null || name.Length == 0)
            {
                return;     // cancelled
            }

            if (!_fat.WriteAllText(name, editor.Text))
            {
                editor.Message("Write failed: " + _fat.ErrorMessage);
                return;
            }

            _path = name;
            editor.Modified = false;
            editor.Message("Saved");
        }

        private static void OnLoad(PicoCalcEditor editor)
        {
            if (_fat == null)
            {
                editor.Message(_cardError);
                return;
            }

            if (editor.Modified && !editor.Confirm("Lose the changes?"))
            {
                return;
            }

            string name = editor.Prompt("Load:", _path);
            if (name == null || name.Length == 0)
            {
                return;
            }

            string text = _fat.ReadAllText(name);
            if (text == null)
            {
                editor.Message("Read failed: " + _fat.ErrorMessage);
                return;
            }

            if (text.Length > editor.MaxLength)
            {
                editor.Message("File too large");
                return;
            }

            _path = name;
            editor.Text = text;     // this also clears Modified
        }

        private static void OnQuit(PicoCalcEditor editor)
        {
            if (!editor.Modified || editor.Confirm("Quit without saving?"))
            {
                editor.Close(true);
            }
        }
    }
}
