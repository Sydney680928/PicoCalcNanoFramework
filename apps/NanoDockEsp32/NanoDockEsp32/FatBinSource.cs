using System;
using PicoCalcNano;

namespace NanoBinScan
{
    // Reads a .bin from the SD card piece by piece. For the launcher only (needs PicoCalcNano.SdCard).
    public class FatBinSource : IBinSource, IDisposable
    {
        private readonly PicoCalcFat _fat;
        private readonly int _length;

        public FatBinSource(PicoCalcFat fat, string path)
        {
            _fat = fat;

            if (!fat.OpenRead(path))
            {
                throw new InvalidOperationException(fat.ErrorMessage);
            }

            _length = (int)fat.ReadLength;
        }

        public int Length { get { return _length; } }

        public void Read(int position, byte[] buffer, int count)
        {
            if (!_fat.Seek((uint)position) || _fat.Read(buffer, count) != count)
            {
                throw new InvalidOperationException("Cannot read the .bin: " + _fat.ErrorMessage);
            }
        }

        public void Dispose()
        {
            _fat.CloseRead();
        }
    }
}
