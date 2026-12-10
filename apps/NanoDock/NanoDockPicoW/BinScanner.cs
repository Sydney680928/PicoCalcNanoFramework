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
using System.Collections;
using System.Text;

namespace NanoBinScan
{
    public class PeInfo
    {
        public int Offset;           // position in the .bin
        public int Size;             // size of the assembly, header included
        public string Name;
        public string Version;
        public uint NativeChecksum;  // 0 = no native part
        public string[] References;  // names of the referenced assemblies
        public bool HasEntryPoint;   // true for a program (it has a Main)
    }

    // Where the .bin is read from: memory (ArrayBinSource) or a file read piece by piece (FatBinSource).
    public interface IBinSource
    {
        int Length { get; }

        // Reads exactly count bytes at 'position' into the start of buffer.
        void Read(int position, byte[] buffer, int count);
    }

    public class ArrayBinSource : IBinSource
    {
        private readonly byte[] _bin;

        public ArrayBinSource(byte[] bin)
        {
            _bin = bin;
        }

        public int Length { get { return _bin.Length; } }

        public void Read(int position, byte[] buffer, int count)
        {
            Array.Copy(_bin, position, buffer, 0, count);
        }
    }

    // Splits a nanoFramework deployment image into its assemblies.
    // Header layout: CLR_RECORD_ASSEMBLY in nf-interpreter (nanoCLR_Types.h).
    public static class BinScanner
    {
        private const int HeaderSize = 124;
        private const int TablesOffset = 40;
        private const int PaddingOffset = 108;
        private const int AssemblyRefSize = 12;

        private const int TblAssemblyRef = 0;
        private const int TblMethodDef = 6;
        private const int TblStrings = 11;
        private const int TblEnd = 15;

        private const int MethodDefSize = 16;
        private const uint EntryPointFlag = 0x08000000;

        // Some names are not stored in the assembly but in a table built into the CLR.
        private const int WellKnownLimit = 0xFFFF - 860;
        private const int WellKnownMscorlib = 0xFFFF - 0x032D;

        public static PeInfo[] Scan(byte[] bin)
        {
            return Scan(new ArrayBinSource(bin));
        }

        // Only reads the headers and the few tables needed, never a whole assembly.
        public static PeInfo[] Scan(IBinSource source)
        {
            ArrayList list = new ArrayList();
            byte[] header = new byte[HeaderSize];
            int offset = 0;

            // The assemblies follow each other, 4-byte aligned. Stop at the first non-header.
            while (offset + HeaderSize <= source.Length)
            {
                source.Read(offset, header, HeaderSize);

                if (!HasMarker(header))
                {
                    break;
                }

                int size = (int)U32(header, TablesOffset + TblEnd * 4);

                if (size < HeaderSize || size > source.Length - offset)
                {
                    throw new ArgumentException("Truncated or invalid assembly at offset " + offset);
                }

                list.Add(ReadInfo(source, header, offset, size));
                offset += (size + 3) & ~3;
            }

            return (PeInfo[])list.ToArray(typeof(PeInfo));
        }

        // Dependencies first. References that are not in the image are ignored.
        public static PeInfo[] LoadOrder(PeInfo[] assemblies)
        {
            ArrayList order = new ArrayList();
            ArrayList visited = new ArrayList();

            foreach (PeInfo pe in assemblies)
            {
                Visit(pe, assemblies, visited, order);
            }

            return (PeInfo[])order.ToArray(typeof(PeInfo));
        }

        // The program of the image: it has an entry point and no other assembly references it.
        public static PeInfo FindMain(PeInfo[] assemblies)
        {
            foreach (PeInfo pe in assemblies)
            {
                if (pe.HasEntryPoint && !IsReferenced(assemblies, pe.Name))
                {
                    return pe;
                }
            }

            return null;
        }

        private static bool IsReferenced(PeInfo[] assemblies, string name)
        {
            foreach (PeInfo pe in assemblies)
            {
                foreach (string reference in pe.References)
                {
                    if (reference == name)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool ReadEntryPoint(IBinSource source, byte[] header, int offset)
        {
            byte[] methods = ReadTable(source, header, offset, TblMethodDef);
            int count = (methods.Length - header[PaddingOffset + TblMethodDef]) / MethodDefSize;

            for (int i = 0; i < count; i++)
            {
                // flags are 4 bytes into the method record
                if ((U32(methods, i * MethodDefSize + 4) & EntryPointFlag) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        // A table goes from its start to the start of the next one (padding included).
        private static byte[] ReadTable(IBinSource source, byte[] header, int offset, int table)
        {
            int start = (int)U32(header, TablesOffset + table * 4);
            int end = (int)U32(header, TablesOffset + (table + 1) * 4);
            byte[] data = new byte[end - start];
            source.Read(offset + start, data, data.Length);
            return data;
        }

        public static PeInfo Find(PeInfo[] assemblies, string name)
        {
            foreach (PeInfo pe in assemblies)
            {
                if (pe.Name == name)
                {
                    return pe;
                }
            }

            return null;
        }

        private static void Visit(PeInfo pe, PeInfo[] all, ArrayList visited, ArrayList order)
        {
            if (visited.Contains(pe))
            {
                return;
            }

            visited.Add(pe);

            foreach (string name in pe.References)
            {
                PeInfo dependency = Find(all, name);

                if (dependency != null)
                {
                    Visit(dependency, all, visited, order);
                }
            }

            order.Add(pe);
        }

        private static PeInfo ReadInfo(IBinSource source, byte[] header, int offset, int size)
        {
            byte[] refs = ReadTable(source, header, offset, TblAssemblyRef);
            byte[] strings = ReadTable(source, header, offset, TblStrings);
            int refCount = (refs.Length - header[PaddingOffset + TblAssemblyRef]) / AssemblyRefSize;

            PeInfo pe = new PeInfo();
            pe.Offset = offset;
            pe.Size = size;
            pe.NativeChecksum = U32(header, 20);
            pe.Version = U16(header, 28) + "." + U16(header, 30) + "." + U16(header, 32) + "." + U16(header, 34);
            pe.Name = ReadString(strings, U16(header, 36));
            pe.References = new string[refCount];
            pe.HasEntryPoint = ReadEntryPoint(source, header, offset);

            for (int i = 0; i < refCount; i++)
            {
                pe.References[i] = ReadString(strings, U16(refs, i * AssemblyRefSize));
            }

            return pe;
        }

        private static bool HasMarker(byte[] b)
        {
            return b[0] == 'N' && b[1] == 'F' && b[2] == 'M' && b[3] == 'R' &&
                   b[4] == 'K' && b[5] == '1' && b[6] == 0;
        }

        private static string ReadString(byte[] strings, int index)
        {
            if (index == WellKnownMscorlib)
            {
                return "mscorlib";
            }

            if (index >= WellKnownLimit)
            {
                return "#" + index;
            }

            int end = index;

            while (end < strings.Length && strings[end] != 0)
            {
                end++;
            }

            return Encoding.UTF8.GetString(strings, index, end - index);
        }

        private static int U16(byte[] b, int o)
        {
            return b[o] | (b[o + 1] << 8);
        }

        private static uint U32(byte[] b, int o)
        {
            return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        }
    }
}
