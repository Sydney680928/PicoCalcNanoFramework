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
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace NanoBinScan
{
    // Loads the application contained in a .bin and returns its Main method.
    // The assemblies already present in the launcher are reused, not loaded again.
    public static class BinLoader
    {
        public delegate void LoadStepEventHandler(string message, int step, int count);
        public static event LoadStepEventHandler LoadStep;

        public static MethodInfo Load(byte[] bin)
        {
            return Load(new ArrayBinSource(bin));
        }

        // Reads the .bin piece by piece: only one assembly at a time is copied from the source.
        public static MethodInfo Load(IBinSource source)
        {
            PeInfo[] assemblies = BinScanner.LoadOrder(BinScanner.Scan(source));
            PeInfo program = BinScanner.FindMain(assemblies);

            if (program == null)
                throw new InvalidOperationException("No program found in the .bin");

            string mainName = program.Name;
            // Check everything first: a failed Assembly.Load cannot be undone without a reboot.
            Check(assemblies, mainName);

            Assembly main = null;
            int step = 0;

            foreach (PeInfo pe in assemblies)
            {
                LoadStep?.Invoke($"Loading {pe.Name} {pe.Version}", ++step, assemblies.Length);

                if (FindLoaded(pe.Name) != null)
                    continue;

                // The CLR keeps the array it is given, so each assembly gets its own.
                byte[] image = new byte[pe.Size];
                source.Read(pe.Offset, image, pe.Size);

                Assembly assembly = Assembly.Load(image);

                if (pe.Name == mainName)
                    main = assembly;
            }

            foreach (Type type in main.GetTypes())
            {
                MethodInfo method = type.GetMethod("Main", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

                if (method != null)
                    return method;
            }

            throw new InvalidOperationException($"No Main method in {mainName}");
        }

        public static void Run(MethodInfo main)
        {
            main.Invoke(null, null);
        }

        private static void Check(PeInfo[] assemblies, string mainName)
        {
            if (FindLoaded(mainName) != null)
                throw new InvalidOperationException($"{mainName} is already loaded");

            StringBuilder errors = new();

            foreach (PeInfo pe in assemblies)
            {
                Assembly loaded = FindLoaded(pe.Name);

                if (loaded == null)
                {
                    if (pe.NativeChecksum != 0)
                    {
                        errors.Append("Missing native library for");
                        errors.Append('\n');
                        errors.Append($"{pe.Name} {pe.Version}");
                        errors.Append('\n');
                        errors.Append('\n');
                    }
                }
                else if (!loaded.FullName.EndsWith("Version=" + pe.Version))
                {
                    var loadedVersion = "?";  
                    var k = loaded.FullName.IndexOf("Version=");

                    if (k != -1)
                        loadedVersion = loaded.FullName.Substring(k + 8);

                    errors.Append("Mismatch version for");
                    errors.Append('\n');
                    errors.Append(pe.Name);
                    errors.Append('\n');
                    errors.Append($"Requered: {pe.Version}");
                    errors.Append('\n');
                    errors.Append($"Provided: {loadedVersion}");
                    errors.Append('\n');
                    errors.Append('\n');
                }
            }

            if (errors.Length > 0)
                throw new InvalidOperationException(errors.ToString());
        }

        private static Assembly FindLoaded(string name)
        {
            try
            {
                return Assembly.Load(name);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
