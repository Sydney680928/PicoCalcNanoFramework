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

using nanoFramework.Hardware.Esp32;
using PicoCalcNano;

namespace PicoCalcDemo
{
    internal static class Pico32Board
    {
        // Display (SPI1)
        private const int DisplaySck = 35, DisplayMosi = 36, DisplayMiso = 37;
        private const int DisplayCs = 38, DisplayDc = 39, DisplayRst = 40;

        // Keyboard (I2C1)
        private const int KeyboardSda = 17, KeyboardScl = 18;

        // SD card (SPI2)
        private const int SdMiso = 42, SdCs = 41, SdSck = 1, SdMosi = 2;

        // Serial port COM1 (USB-C of the PicoCalc, UART1 of the ESP32)
        private const int SerialTx = 11, SerialRx = 12;

        // Speakers
        private const int SoundLeft = 7, SoundRight = 8;

        public const int DisplaySpiBus = 1;
        public const int SdSpiBus = 2;
        public const int KeyboardI2cBus = 1;
        public const int KeyboardAddress = 0x1F;

        public static void Configure()
        {
            // The firmware wants MISO too, even if the display driver only writes.
            Configuration.SetPinFunction(DisplaySck, DeviceFunction.SPI1_CLOCK);
            Configuration.SetPinFunction(DisplayMosi, DeviceFunction.SPI1_MOSI);
            Configuration.SetPinFunction(DisplayMiso, DeviceFunction.SPI1_MISO);

            Configuration.SetPinFunction(KeyboardSda, DeviceFunction.I2C1_DATA);
            Configuration.SetPinFunction(KeyboardScl, DeviceFunction.I2C1_CLOCK);

            Configuration.SetPinFunction(SdSck, DeviceFunction.SPI2_CLOCK);
            Configuration.SetPinFunction(SdMosi, DeviceFunction.SPI2_MOSI);
            Configuration.SetPinFunction(SdMiso, DeviceFunction.SPI2_MISO);

            Configuration.SetPinFunction(SerialTx, DeviceFunction.COM1_TX);
            Configuration.SetPinFunction(SerialRx, DeviceFunction.COM1_RX);

            // PWM1 and PWM3 belong to two different LEDC timers, so the two speakers can play different notes at once.
            Configuration.SetPinFunction(SoundLeft, DeviceFunction.PWM1);
            Configuration.SetPinFunction(SoundRight, DeviceFunction.PWM3);

            PicoCalcDisplay.SpiBusId = DisplaySpiBus;
            PicoCalcDisplay.PinSck = DisplaySck;
            PicoCalcDisplay.PinMosi = DisplayMosi;
            PicoCalcDisplay.PinCs = DisplayCs;
            PicoCalcDisplay.PinDc = DisplayDc;
            PicoCalcDisplay.PinRst = DisplayRst;

            PicoCalcSdCard.SpiBusId = SdSpiBus;
            PicoCalcSdCard.PinCs = SdCs;

            PicoCalcSound.PinLeft = SoundLeft;
            PicoCalcSound.PinRight = SoundRight;
        }
    }
}