using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// avr-gcc 8.5 -Os -DF_CPU=8000000UL firmware built for each of the ATtiny24, ATtiny44 and ATtiny84 and run
/// on the matching preset: the Timer0 tick, fast PWM on Timer0 and Timer1, INT0, both pin change groups,
/// the ADC, the EEPROM, the watchdog and CLKPR.
/// </summary>
[TestFixture]
public class ATtinyX4FirmwareTests
{
    // Timer0 in fast PWM mode 7 with OCR0A = 124 and clk/64 overflows every 8,000 cycles (1 ms); the
    // TIM0_OVF ISR toggles PA0 every 10 ticks. After 10 toggles: cli; CLKPR = 0x80; CLKPR = 1; sei.
    private static readonly Dictionary<string, string> Tick = new()
    {
        ["ATtiny24"] = """
            :1000000010C01DC01CC01BC01AC019C018C017C02A
            :1000100016C015C014C014C012C011C010C00FC04B
            :100020000EC011241FBECFEDCDBF20E0A0E6B0E092
            :1000300001C01D92A236B207E1F720D034C0E0CF54
            :100040001F921FB61F9211248F939F93809161007E
            :100050008F5F809361008A3059F4109261008BB3F6
            :1000600091E089278BBB809160008F5F8093600057
            :100070009F918F911F901FBE1F90189581E08ABBA2
            :100080009CE796BF93E090BF9BE093BF89BF7894B5
            :10009000809160008A30E0F3F89480E886BD81E0CA
            :0A00A00086BD7894FFCFF894FFCFDF
            :00000001FF
            """,
        ["ATtiny44"] = """
            :1000000010C01FC01EC01DC01CC01BC01AC019C01C
            :1000100018C017C016C016C014C013C012C011C03B
            :1000200010C011241FBECFE5D1E0DEBFCDBF20E060
            :10003000A0E6B0E001C01D92A236B207E1F720D0E1
            :1000400034C0DECF1F921FB61F9211248F939F934F
            :10005000809161008F5F809361008A3059F4109223
            :1000600061008BB391E089278BBB809160008F5F2B
            :10007000809360009F918F911F901FBE1F901895D5
            :1000800081E08ABB9CE796BF93E090BF9BE093BF63
            :1000900089BF7894809160008A30E0F3F89480E81A
            :0E00A00086BD81E086BD7894FFCFF894FFCF37
            :00000001FF
            """,
        ["ATtiny84"] = """
            :1000000010C01FC01EC01DC01CC01BC01AC019C01C
            :1000100018C017C016C016C014C013C012C011C03B
            :1000200010C011241FBECFE5D2E0DEBFCDBF20E05F
            :10003000A0E6B0E001C01D92A236B207E1F720D0E1
            :1000400034C0DECF1F921FB61F9211248F939F934F
            :10005000809161008F5F809361008A3059F4109223
            :1000600061008BB391E089278BBB809160008F5F2B
            :10007000809360009F918F911F901FBE1F901895D5
            :1000800081E08ABB9CE796BF93E090BF9BE093BF63
            :1000900089BF7894809160008A30E0F3F89480E81A
            :0E00A00086BD81E086BD7894FFCFF894FFCF37
            :00000001FF
            """,
    };

    // Timer0 fast PWM, clk/8: OCR0A = 63 on PB2 and OCR0B = 191 on PA7. Timer1 mode 14, clk/1, ICR1 = 999:
    // OCR1A = 249 on PA6 and OCR1B = 749 on PA5. Mode 14 is selected before ICR1 is written, the only order the
    // datasheet allows ("The ICR1 Register can only be written when using a Waveform Generation mode that utilizes
    // the ICR1 Register for defining the counter's TOP value", 12.5).
    private static readonly Dictionary<string, string> Pwm = new()
    {
        ["ATtiny24"] = """
            :1000000010C015C014C013C012C011C010C00FC062
            :100010000EC00DC00CC00BC00AC009C008C007C08C
            :1000200006C011241FBECFEDCDBF02D020C0E8CF47
            :100030008FE386BF8FEB8CBF83EA80BF82E083BFF4
            :1000400084E087BB80EE8ABB82EA8FBD88E18EBDEB
            :1000500087EE93E095BD84BD89EF90E09BBD8ABD9E
            :100060008DEE92E099BD88BD89E18EBDFFCFF894F9
            :02007000FFCFC0
            :00000001FF
            """,
        ["ATtiny44"] = """
            :1000000010C017C016C015C014C013C012C011C054
            :1000100010C00FC00EC00DC00CC00BC00AC009C07C
            :1000200008C011241FBECFE5D1E0DEBFCDBF02D096
            :1000300020C0E6CF8FE386BF8FEB8CBF83EA80BF03
            :1000400082E083BF84E087BB80EE8ABB82EA8FBDFB
            :1000500088E18EBD87EE93E095BD84BD89EF90E089
            :100060009BBD8ABD8DEE92E099BD88BD89E18EBDB4
            :06007000FFCFF894FFCF62
            :00000001FF
            """,
        ["ATtiny84"] = """
            :1000000010C017C016C015C014C013C012C011C054
            :1000100010C00FC00EC00DC00CC00BC00AC009C07C
            :1000200008C011241FBECFE5D2E0DEBFCDBF02D095
            :1000300020C0E6CF8FE386BF8FEB8CBF83EA80BF03
            :1000400082E083BF84E087BB80EE8ABB82EA8FBDFB
            :1000500088E18EBD87EE93E095BD84BD89EF90E089
            :100060009BBD8ABD8DEE92E099BD88BD89E18EBDB4
            :06007000FFCFF894FFCF62
            :00000001FF
            """,
    };

    // ADC7 against Vcc to 0x60 and against 1.1 V to 0x62; eeprom_write_byte(5, 0x5A), then bytes 5 and 6
    // read back to 0x64 and 0x65; 0xA5 at 0x66. Then INT0 (PB2, rising) toggles PA1, PCINT0 copies PA0 to
    // PA2 and PCINT8 copies PB0 to PA3.
    private static readonly Dictionary<string, string> Io = new()
    {
        ["ATtiny24"] = """
            :1000000010C016C022C027C012C011C010C00FC03F
            :100010000EC00DC00CC00BC00AC009C008C007C08C
            :1000200006C011241FBECFEDCDBF1BD065C0E8CFE9
            :100030008F938FB78F939F938BB392E089278BBB5E
            :100040009F918F918FBF8F911895C89B02C0DA9AAC
            :100050001895DA98FDCFB09B02C0DB9A1895DB9813
            :10006000FDCF87E087B986EC86B93699FECF84B19B
            :1000700095B1909361008093600087E887B9369AC4
            :100080003699FECF84B195B190936300809362005E
            :100090006AE585E090E022D085E090E017D080937B
            :1000A000640086E090E012D08093650085B783609D
            :1000B00085BF8EE08ABB81E082BB80BD80E78ABFBE
            :1000C0008BBF85EA809366007894FFCFE199FECFDD
            :1000D0001FBA8EBBE09A99278DB30895262FE19918
            :1000E000FECF1CBA1FBA8EBB2DBB0FB6F894E29A96
            :0C00F000E19A0FBE01960895F894FFCF2E
            :00000001FF
            """,
        ["ATtiny44"] = """
            :1000000010C018C024C029C014C013C012C011C031
            :1000100010C00FC00EC00DC00CC00BC00AC009C07C
            :1000200008C011241FBECFE5D1E0DEBFCDBF1BD07D
            :1000300065C0E6CF8F938FB78F939F938BB392E07A
            :1000400089278BBB9F918F918FBF8F911895C89BEC
            :1000500002C0DA9A1895DA98FDCFB09B02C0DB9AFD
            :100060001895DB98FDCF87E087B986EC86B936997D
            :10007000FECF84B195B1909361008093600087E8D2
            :1000800087B9369A3699FECF84B195B190936300C3
            :10009000809362006AE585E090E022D085E090E000
            :1000A00017D08093640086E090E012D080936500C2
            :1000B00085B7836085BF8EE08ABB81E082BB80BD4F
            :1000C00080E78ABF8BBF85EA809366007894FFCF74
            :1000D000E199FECF1FBA8EBBE09A99278DB30895A0
            :1000E000262FE199FECF1CBA1FBA8EBB2DBB0FB6CF
            :1000F000F894E29AE19A0FBE01960895F894FFCF22
            :00000001FF
            """,
        ["ATtiny84"] = """
            :1000000010C018C024C029C014C013C012C011C031
            :1000100010C00FC00EC00DC00CC00BC00AC009C07C
            :1000200008C011241FBECFE5D2E0DEBFCDBF1BD07C
            :1000300065C0E6CF8F938FB78F939F938BB392E07A
            :1000400089278BBB9F918F918FBF8F911895C89BEC
            :1000500002C0DA9A1895DA98FDCFB09B02C0DB9AFD
            :100060001895DB98FDCF87E087B986EC86B936997D
            :10007000FECF84B195B1909361008093600087E8D2
            :1000800087B9369A3699FECF84B195B190936300C3
            :10009000809362006AE585E090E022D085E090E000
            :1000A00017D08093640086E090E012D080936500C2
            :1000B00085B7836085BF8EE08ABB81E082BB80BD4F
            :1000C00080E78ABF8BBF85EA809366007894FFCF74
            :1000D000E199FECF9FBB8EBBE09A99278DB308951F
            :1000E000262FE199FECF1CBA9FBB8EBB2DBB0FB64E
            :1000F000F894E29AE19A0FBE01960895F894FFCF22
            :00000001FF
            """,
    };

    // MCUSR saved and cleared, wdt_disable; PA1 = WDRF; a pulse on PA0; wdt_enable(WDTO_15MS); for (;;).
    private static readonly Dictionary<string, string> Wdt = new()
    {
        ["ATtiny24"] = """
            :1000000010C015C014C013C012C011C010C00FC062
            :100010000EC00DC00CC00BC00AC009C008C007C08C
            :1000200006C011241FBECFEDCDBF02D01AC0E8CF4D
            :1000300084B714BE0FB6F894A89591B5986191BD98
            :1000400011BC0FBE93E09ABB83FDD99AD89AD89879
            :1000500088E198E00FB6F894A89581BD0FBE91BDD8
            :06006000FFCFF894FFCF72
            :00000001FF
            """,
        ["ATtiny44"] = """
            :1000000010C017C016C015C014C013C012C011C054
            :1000100010C00FC00EC00DC00CC00BC00AC009C07C
            :1000200008C011241FBECFE5D1E0DEBFCDBF02D096
            :100030001AC0E6CF84B714BE0FB6F894A89591B550
            :10004000986191BD11BC0FBE93E09ABB83FDD99A14
            :10005000D89AD89888E198E00FB6F894A89581BD11
            :0A0060000FBE91BDFFCFF894FFCF53
            :00000001FF
            """,
        ["ATtiny84"] = """
            :1000000010C017C016C015C014C013C012C011C054
            :1000100010C00FC00EC00DC00CC00BC00AC009C07C
            :1000200008C011241FBECFE5D2E0DEBFCDBF02D095
            :100030001AC0E6CF84B714BE0FB6F894A89591B550
            :10004000986191BD11BC0FBE93E09ABB83FDD99A14
            :10005000D89AD89888E198E00FB6F894A89581BD11
            :0A0060000FBE91BDFFCFF894FFCF53
            :00000001FF
            """,
    };

    private const int TickCycles = 8_000;

    private static ATtinyX4Simulation Create(string chip) => chip switch
    {
        "ATtiny24" => ATtinyX4Simulation.ATtiny24(),
        "ATtiny44" => ATtinyX4Simulation.ATtiny44(),
        _ => ATtinyX4Simulation.ATtiny84(),
    };

    [TestCase("ATtiny24")]
    [TestCase("ATtiny44")]
    [TestCase("ATtiny84")]
    public void Timer0Overflow_TicksEveryMillisecond(string chip)
    {
        var tiny = Create(chip);
        tiny.WithHex(Tick[chip]);
        var pa0 = new PinEdges(tiny, tiny.PortA, 0);

        tiny.RunMilliseconds(95);

        Assert.That(pa0.Edges, Has.Count.EqualTo(9));
        Assert.That(pa0.Intervals(), Has.All.InRange(10 * TickCycles - 4, 10 * TickCycles + 4));
    }

    [TestCase("ATtiny24")]
    [TestCase("ATtiny44")]
    [TestCase("ATtiny84")]
    public void Clkpr_HalvesTheClock_TimeFollows(string chip)
    {
        var tiny = Create(chip);
        tiny.WithHex(Tick[chip]);
        var pa0 = new PinEdges(tiny, tiny.PortA, 0);

        // 100 ms at 8 MHz, then 200 ms at 4 MHz: 10 toggles 10 ms apart, then 10 toggles 20 ms apart
        tiny.RunMilliseconds(305);

        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(4_000_000));
        Assert.That(pa0.Edges, Has.Count.EqualTo(20));
        var start = tiny.Cpu.Cycles;
        tiny.RunMilliseconds(100);
        Assert.That(tiny.Cpu.Cycles - start, Is.InRange(400_000UL, 400_004UL));
    }

    [TestCase("ATtiny24")]
    [TestCase("ATtiny44")]
    [TestCase("ATtiny84")]
    public void FastPwm_Timer0AndTimer1(string chip)
    {
        var tiny = Create(chip);
        tiny.WithHex(Pwm[chip]);
        var oc0a = new PinEdges(tiny, tiny.PortB, 2);
        var oc0b = new PinEdges(tiny, tiny.PortA, 7);
        var oc1a = new PinEdges(tiny, tiny.PortA, 6);
        var oc1b = new PinEdges(tiny, tiny.PortA, 5);

        tiny.RunMilliseconds(5);

        Assert.Multiple(() =>
        {
            Assert.That(oc0a.Duty(1000), Is.EqualTo(64.0 / 256));
            Assert.That(oc0b.Duty(1000), Is.EqualTo(192.0 / 256));
            Assert.That(oc0a.Periods(1000), Has.All.EqualTo(2048));
            Assert.That(oc1a.Duty(1000), Is.EqualTo(250.0 / 1000));
            Assert.That(oc1b.Duty(1000), Is.EqualTo(750.0 / 1000));
            Assert.That(oc1a.Periods(1000), Has.All.EqualTo(1000));
        });
    }

    [TestCase("ATtiny24")]
    [TestCase("ATtiny44")]
    [TestCase("ATtiny84")]
    public void Adc_Eeprom_Int0_BothPinChangeGroups(string chip)
    {
        var tiny = Create(chip);
        tiny.WithHex(Io[chip]);
        tiny.Adc.ChannelValues[7] = 0.55;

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
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(1), Is.EqualTo(PinState.High), "INT0 rising edge");
        tiny.PortB.SetPinValue(2, false);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(1), Is.EqualTo(PinState.High), "falling edge ignored");
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(1), Is.EqualTo(PinState.Low), "second rising edge");

        tiny.PortA.SetPinValue(0, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(2), Is.EqualTo(PinState.High), "PCINT0 high");
        tiny.PortA.SetPinValue(0, false);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(2), Is.EqualTo(PinState.Low), "PCINT0 low");

        tiny.PortB.SetPinValue(0, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(3), Is.EqualTo(PinState.High), "PCINT8 high");
        tiny.PortB.SetPinValue(0, false);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortA.GetPinState(3), Is.EqualTo(PinState.Low), "PCINT8 low");
    }

    [TestCase("ATtiny24")]
    [TestCase("ATtiny44")]
    [TestCase("ATtiny84")]
    // A 16 ms time-out, then the reset holds the chip: the default fuses select the calibrated oscillator with SUT = 10,
    // "6 CK" and "14CK + 64 ms" (Start-up Times for the Internal Calibrated RC Oscillator), 8K watchdog oscillator cycles
    public void Watchdog_ResetsTheChipEvery80Ms(string chip)
    {
        var tiny = Create(chip);
        tiny.WithHex(Wdt[chip]);
        var boot = new PinEdges(tiny, tiny.PortA, 0);

        // Boots at 0, 80, ..., 400 ms; at 410 ms the last one is running, before its time-out at 416 ms
        tiny.RunMilliseconds(410);

        Assert.That(boot.Rises, Has.Count.EqualTo(6));
        Assert.That(boot.Periods().Select(c => c / 8_000.0), Has.All.InRange(80.0, 80.1), "ms between boots");
        Assert.That(tiny.PortA.GetPinState(1), Is.EqualTo(PinState.High), "WDRF seen after a watchdog reset");
    }

    [TestCase("ATtiny24", 128u)]
    [TestCase("ATtiny44", 256u)]
    [TestCase("ATtiny84", 512u)]
    public void Eeprom_SizeFollowsTheVariant(string chip, uint size)
    {
        var tiny = Create(chip);

        Assert.That(((EepromMemoryBackend)tiny.Eeprom.Backend).ToArray(), Has.Length.EqualTo(size));
    }
}
