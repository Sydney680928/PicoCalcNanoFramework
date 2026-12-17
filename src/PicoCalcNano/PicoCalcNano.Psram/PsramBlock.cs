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

namespace PicoCalcNano
{
    /// <summary>
    /// An area allocated in a PsramArena. All offsets are relative to the start of the block.
    /// </summary>
    public class PsramBlock
    {
        private readonly IPsramDevice _device;

        internal PsramBlock(IPsramDevice device, int address, int size)
        {
            _device = device;
            Address = address;
            Size = size;
            IsValid = true;
        }

        /// <summary>Absolute address in the device (informative).</summary>
        public int Address { get; }

        /// <summary>Size of the block, in bytes.</summary>
        public int Size { get; }

        /// <summary>False once the block has been freed by Release or Reset.</summary>
        public bool IsValid { get; private set; }

        internal void Invalidate() => IsValid = false;

        /// <summary>Fills the whole buffer from the block, starting at position.</summary>
        public void Read(int position, byte[] buffer)
        {
            if (buffer == null) throw new ArgumentNullException();
            Read(position, buffer, 0, buffer.Length);
        }

        public void Read(int position, byte[] buffer, int offset, int count)
        {
            Check(position, count);
            _device.Read(Address + position, buffer, offset, count);
        }

        /// <summary>Writes the whole buffer into the block, starting at position.</summary>
        public void Write(int position, byte[] buffer)
        {
            if (buffer == null) throw new ArgumentNullException();
            Write(position, buffer, 0, buffer.Length);
        }

        public void Write(int position, byte[] buffer, int offset, int count)
        {
            Check(position, count);
            _device.Write(Address + position, buffer, offset, count);
        }

        private void Check(int position, int count)
        {
            if (!IsValid) throw new InvalidOperationException();
            if (position < 0 || count < 0 || position > Size - count) throw new ArgumentOutOfRangeException();
        }
    }
}
