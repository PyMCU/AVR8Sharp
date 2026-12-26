using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// avr-gcc 8.5 -Os -mmcu=attiny13a -DF_CPU=9600000UL firmware on the ATtiny13 preset: the Timer0 tick,
/// fast PWM, INT0, the pin change interrupt, the ADC, the EEPROM, the watchdog and CLKPR.
/// </summary>
[TestFixture]
public class ATtiny13FirmwareTests
{
    // Timer0 in fast PWM mode 7 with OCR0A = 149 and clk/64 overflows every 9,600 cycles (1 ms); the
    // TIM0_OVF ISR toggles PB3 every 10 ticks. After 10 toggles: cli; CLKPR = 0x80; CLKPR = 1; sei.
    private const string Tick = """
        :1000000009C016C015C015C013C012C011C010C061
        :100010000FC00EC011241FBECFE9CDBF20E0A0E667
        :10002000B0E001C01D92A236B207E1F720D035C082
        :10003000E7CF1F921FB61F9211248F939F93809139
        :1000400061008F5F809361008A3059F410926100E3
        :1000500088B398E0892788BB809160008F5F809388
        :1000600060009F918F911F901FBE1F90189588E090
        :1000700087BB85E986BF83E08FBD8BE083BF82E0CD
        :1000800089BF7894809160008A30E0F3F89480E82A
        :0E00900086BD81E086BD7894FFCFF894FFCF47
        :00000001FF
        """;

    // Fast PWM, clk/8: OCR0A = 63 on PB0 and OCR0B = 191 on PB1.
    private const string Pwm = """
        :1000000009C00EC00DC00CC00BC00AC009C008C09A
        :1000100007C006C011241FBECFE9CDBF02D00CC05F
        :10002000EFCF8FE386BF8FEB89BD83EA8FBD82E080
        :0C00300083BF83E087BBFFCFF894FFCFB5
        :00000001FF
        """;

    // ADC1 against Vcc to 0x60 and against 1.1 V to 0x62; eeprom_write_byte(5, 0x5A), then bytes 5 and 6
    // read back to 0x64 and 0x65; 0xA5 at 0x66. Then INT0 (PB1, rising) toggles PB0 and PCINT3 copies
    // PB3 to PB4.
    private const string Io = """
        :1000000009C00FC01BC00CC00BC00AC009C008C08B
        :1000100007C006C011241FBECFE9CDBF15D05CC0FC
        :10002000EFCF8F938FB78F939F9388B391E08927FA
        :1000300088BB9F918F918FBF8F911895B39B02C002
        :10004000C49A1895C498FDCF81E087B986EC86B92B
        :100050003699FECF84B195B1909361008093600092
        :1000600081E487B9369A3699FECF84B195B19093E1
        :100070006300809362006AE585E090E020D085E02F
        :1000800090E016D08093640086E090E011D08093D9
        :10009000650085B7836085BF81E187BB88E085BB4C
        :1000A00080E68ABF8BBF85EA809366007894FFCF95
        :1000B000E199FECF8EBBE09A99278DB30895262F44
        :1000C000E199FECF1CBA8EBB2DBB0FB6F894E29A15
        :0C00D000E19A0FBE01960895F894FFCF4E
        :00000001FF
        """;

    // MCUSR saved and cleared, wdt_disable; PB1 = WDRF; a pulse on PB0; wdt_enable(WDTO_15MS); for (;;).
    private const string Wdt = """
        :1000000009C00EC00DC00CC00BC00AC009C008C09A
        :1000100007C006C011241FBECFE9CDBF02D01AC051
        :10002000EFCF84B714BE0FB6F894A89591B5986138
        :1000300091BD11BC0FBE93E097BB83FDC19AC09ADE
        :10004000C09888E198E00FB6F894A89581BD0FBEDE
        :0800500091BDFFCFF894FFCF32
        :00000001FF
        """;

    private const int TickCycles = 9_600;

    [Test]
    public void Timer0Overflow_TicksEveryMillisecond()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(Tick);
        var pb3 = new PinEdges(tiny, tiny.PortB, 3);

        tiny.RunMilliseconds(95);

        Assert.That(pb3.Edges, Has.Count.EqualTo(9));
        Assert.That(pb3.Intervals(), Has.All.InRange(10 * TickCycles - 4, 10 * TickCycles + 4));
    }

    [Test]
    public void Clkpr_HalvesTheClock_TimeFollows()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(Tick);
        var pb3 = new PinEdges(tiny, tiny.PortB, 3);

        // 100 ms at 9.6 MHz, then 200 ms at 4.8 MHz: 10 toggles 10 ms apart, then 10 toggles 20 ms apart
        tiny.RunMilliseconds(305);

        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(4_800_000));
        Assert.That(pb3.Edges, Has.Count.EqualTo(20));
        var start = tiny.Cpu.Cycles;
        tiny.RunMilliseconds(100);
        Assert.That(tiny.Cpu.Cycles - start, Is.InRange(480_000UL, 480_004UL));
    }

    [Test]
    public void FastPwm_BothChannels()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(Pwm);
        var pb0 = new PinEdges(tiny, tiny.PortB, 0);
        var pb1 = new PinEdges(tiny, tiny.PortB, 1);

        tiny.RunMilliseconds(5);

        Assert.Multiple(() =>
        {
            Assert.That(pb0.Duty(1000), Is.EqualTo(64.0 / 256));
            Assert.That(pb1.Duty(1000), Is.EqualTo(192.0 / 256));
            Assert.That(pb0.Periods(1000), Has.All.EqualTo(2048));
            Assert.That(pb1.Periods(1000), Has.All.EqualTo(2048));
        });
    }

    [Test]
    public void Adc_Eeprom_Int0_PinChange()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(Io);
        tiny.Adc.ChannelValues[1] = 0.55;

        tiny.RunUntilMs(s => s.Data[0x66] == 0xA5, 20);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[0x60] | tiny.Data[0x61] << 8, Is.EqualTo(113), "0.55 V against 5 V: 112.64 LSB, the nearest code");
            Assert.That(tiny.Data[0x62] | tiny.Data[0x63] << 8, Is.EqualTo(512), "0.55 V against 1.1 V");
            Assert.That(tiny.Data[0x64], Is.EqualTo(0x5A));
            Assert.That(tiny.Data[0x65], Is.EqualTo(0xFF));
            Assert.That(tiny.Eeprom.Backend.ReadMemory(5), Is.EqualTo(0x5A));
        });

        tiny.RunMicroseconds(10);
        tiny.PortB.SetPinValue(1, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.High), "INT0 rising edge");
        tiny.PortB.SetPinValue(1, false);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.High), "falling edge ignored");
        tiny.PortB.SetPinValue(1, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.Low), "second rising edge");

        tiny.PortB.SetPinValue(3, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(4), Is.EqualTo(PinState.High), "PCINT3 high");
        tiny.PortB.SetPinValue(3, false);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(4), Is.EqualTo(PinState.Low), "PCINT3 low");
    }

    [Test]
    // A 16 ms time-out, then the reset holds the chip: the default fuses select the calibrated oscillator with SUT = 10,
    // "6 CK" and "14CK + 64 ms" (Start-up Times for the Internal Calibrated RC Oscillator), 8K watchdog oscillator cycles
    public void Watchdog_ResetsTheChipEvery80Ms()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(Wdt);
        var boot = new PinEdges(tiny, tiny.PortB, 0);

        // Boots at 0, 80, ..., 400 ms; at 410 ms the last one is running, before its time-out at 416 ms
        tiny.RunMilliseconds(410);

        Assert.That(boot.Rises, Has.Count.EqualTo(6));
        Assert.That(boot.Periods().Select(c => c / 9_600.0), Has.All.InRange(80.0, 80.1), "ms between boots");
        Assert.That(tiny.PortB.GetPinState(1), Is.EqualTo(PinState.High), "WDRF seen after a watchdog reset");
    }
}
