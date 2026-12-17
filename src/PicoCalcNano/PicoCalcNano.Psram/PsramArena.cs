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

namespace PicoCalcNano
{
    /// <summary>Position in an arena, returned by Mark() and consumed by Release().</summary>
    public class PsramMark
    {
        internal PsramMark(PsramArena arena, int epoch, int count, PsramBlock last)
        {
            Arena = arena;
            Epoch = epoch;
            Count = count;
            Last = last;
        }

        internal PsramArena Arena { get; }
        internal int Epoch { get; }
        internal int Count { get; }
        internal PsramBlock Last { get; }
    }

    /// <summary>
    /// Stack-like allocator over a region of a PSRAM device. Not thread safe.
    /// </summary>
    public class PsramArena
    {
        private const int Alignment = 4;

        private readonly IPsramDevice _device;
        private readonly int _start;
        private readonly ArrayList _blocks = new ArrayList();
        private int _top;
        private int _epoch;

        /// <summary>Arena over the whole device.</summary>
        public PsramArena(IPsramDevice device) : this(device, 0, device.Size) { }

        /// <summary>Arena over a part of the device (the rest can be used for something else).</summary>
        public PsramArena(IPsramDevice device, int start, int size)
        {
            if (device == null) throw new ArgumentNullException();
            if (start < 0 || size <= 0 || start > device.Size - size) throw new ArgumentOutOfRangeException();

            _device = device;
            _start = start;
            Size = size;
        }

        public int Size { get; }
        public int Used => _top;
        public int Free => Size - _top;
        public int BlockCount => _blocks.Count;

        /// <summary>Allocates a block. Its content is undefined. Throws OutOfMemoryException if it does not fit.</summary>
        public PsramBlock Alloc(int size)
        {
            if (size <= 0) throw new ArgumentOutOfRangeException();
            if (size > Free) throw new OutOfMemoryException();

            var block = new PsramBlock(_device, _start + _top, size);
            _blocks.Add(block);

            int padding = (Alignment - size % Alignment) % Alignment;
            int step = size + padding;
            _top += step > Free ? Free : step;

            return block;
        }

        /// <summary>Remembers the current position.</summary>
        public PsramMark Mark()
        {
            int count = _blocks.Count;
            return new PsramMark(this, _epoch, count, count == 0 ? null : (PsramBlock)_blocks[count - 1]);
        }

        /// <summary>Frees every block allocated since the mark was taken.</summary>
        public void Release(PsramMark mark)
        {
            if (mark == null) throw new ArgumentNullException();
            if (mark.Arena != this || mark.Epoch != _epoch || mark.Count > _blocks.Count) throw new InvalidOperationException();
            if (mark.Count > 0 && _blocks[mark.Count - 1] != mark.Last) throw new InvalidOperationException();

            if (mark.Count == _blocks.Count) return;

            _top = ((PsramBlock)_blocks[mark.Count]).Address - _start;

            while (_blocks.Count > mark.Count)
            {
                int i = _blocks.Count - 1;
                ((PsramBlock)_blocks[i]).Invalidate();
                _blocks.RemoveAt(i);
            }
        }

        /// <summary>Frees everything. All blocks and marks become invalid.</summary>
        public void Reset()
        {
            for (int i = 0; i < _blocks.Count; i++) ((PsramBlock)_blocks[i]).Invalidate();
            _blocks.Clear();
            _top = 0;
            _epoch++;
        }
    }
}
