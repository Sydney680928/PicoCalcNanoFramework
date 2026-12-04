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

// Screenshots as BMP files.
//
// The display cannot be read back (the panel has no MISO wire), so a screenshot is rebuilt from what the driver knows:
//   - the text screen (PicoCalcTextScreen.ToBmp / WriteBmp, PicoCalcConsole.ScreenshotBmp / WriteScreenshot):
//     4 bits per pixel with the 16 colors of the palette, 320 x 320, 51318 bytes. The colors are exact.
//   - a canvas (PicoCalcCanvas.ToBmp / WriteBmp): 24 bits per pixel.
//
// ToBmp returns the whole file in a byte array, ready for PicoCalcFat.WriteFile. WriteBmp gives the file piece by piece
// to a PicoCalcBmpSink, for when the whole file does not fit in memory.

namespace PicoCalcNano
{
    /// <summary>
    /// Receives a BMP file piece by piece, in order: the first 'count' bytes of 'data' are the next bytes of the file.
    /// 'data' is reused for the next piece as soon as the method returns: use or copy the bytes before returning.
    /// </summary>
    public delegate void PicoCalcBmpSink(byte[] data, int count);

    public static class PicoCalcBmp
    {
        public const int FileHeaderSize = 14;
        public const int InfoHeaderSize = 40;

        // Writes the 14 bytes of the file header and the 40 bytes of the info header (54 bytes) at 'offset'.
        // The image is stored bottom row first (positive height), the usual way.
        public static void WriteHeaders(byte[] b, int offset, int width, int height, int bitsPerPixel, int paletteColors, int fileSize, int imageSize)
        {
            int dataOffset = FileHeaderSize + InfoHeaderSize + paletteColors * 4;

            b[offset] = (byte)'B';
            b[offset + 1] = (byte)'M';
            PutInt(b, offset + 2, fileSize);
            PutInt(b, offset + 6, 0);
            PutInt(b, offset + 10, dataOffset);

            int info = offset + FileHeaderSize;
            PutInt(b, info, InfoHeaderSize);
            PutInt(b, info + 4, width);
            PutInt(b, info + 8, height);
            b[info + 12] = 1;                      // planes
            b[info + 13] = 0;
            b[info + 14] = (byte)bitsPerPixel;
            b[info + 15] = 0;
            PutInt(b, info + 16, 0);               // no compression
            PutInt(b, info + 20, imageSize);
            PutInt(b, info + 24, 2835);            // 72 dpi
            PutInt(b, info + 28, 2835);
            PutInt(b, info + 32, paletteColors);
            PutInt(b, info + 36, paletteColors);
        }

        public static void PutInt(byte[] b, int offset, int value)
        {
            b[offset] = (byte)value;
            b[offset + 1] = (byte)(value >> 8);
            b[offset + 2] = (byte)(value >> 16);
            b[offset + 3] = (byte)(value >> 24);
        }
    }
}
