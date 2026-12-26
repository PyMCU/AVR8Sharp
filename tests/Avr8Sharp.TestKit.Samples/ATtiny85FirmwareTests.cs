using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// avr-gcc 8.5 -Os -mmcu=attiny85 -DF_CPU=8000000UL firmware on the ATtiny85 preset: the Timer0 tick,
/// fast PWM, INT0, the pin change interrupt, the ADC, the EEPROM, the watchdog and CLKPR.
/// </summary>
[TestFixture]
public class ATtiny85FirmwareTests
{
    // Timer0 in fast PWM mode 7 with OCR0A = 124 and clk/64 overflows every 8,000 cycles (1 ms); the
    // TIM0_OVF ISR toggles PB3 every 10 ticks. After 10 toggles: cli; CLKPR = 0x80; CLKPR = 1; sei.
    private const string Tick = """
        :100000000EC01DC01CC01BC01AC01AC018C017C02B
        :1000100016C015C014C013C012C011C010C01124E6
        :100020001FBECFE5D2E0DEBFCDBF20E0A0E6B0E04E
        :1000300001C01D92A236B207E1F720D035C0E0CF53
        :100040001F921FB61F9211248F939F93809161007E
        :100050008F5F809361008A3059F41092610088B3F9
        :1000600098E0892788BB809160008F5F8093600053
        :100070009F918F911F901FBE1F90189588E087BB9E
        :100080008CE789BD83E08ABD8BE083BF82E089BFB6
        :100090007894809160008A30E0F3F89480E886BD1F
        :0C00A00081E086BD7894FFCFF894FFCF7C
        :00000001FF
        """;

    // Timer0 fast PWM, clk/8: OCR0A = 63 on PB0 and OCR0B = 191 on PB1. Timer1 PWM1B with OCR1C = 199,
    // OCR1B = 49 and clk/8 on PB4.
    private const string Pwm = """
        :100000000EC015C014C013C012C011C010C00FC064
        :100010000EC00DC00CC00BC00AC009C008C011241E
        :100020001FBECFE5D2E0DEBFCDBF02D014C0E8CF07
        :100030008FE389BD8FEB88BD83EA8ABD82E083BFF1
        :1000400083E187BB87EC8DBD81E38BBD80E68CBDF2
        :0A00500084E080BFFFCFF894FFCFDB
        :00000001FF
        """;

    // ADC1 against Vcc to 0x60 and against 1.1 V to 0x62; eeprom_write_byte(5, 0x5A), then bytes 5 and 6
    // read back to 0x64 and 0x65; 0xA5 at 0x66. Then INT0 (PB2, rising) toggles PB0 and PCINT3 copies
    // PB3 to PB4.
    private const string Io = """
        :100000000EC016C022C013C012C011C010C00FC055
        :100010000EC00DC00CC00BC00AC009C008C011241E
        :100020001FBECFE5D2E0DEBFCDBF15D05EC0E8CFAA
        :100030008F938FB78F939F9388B391E0892788BB65
        :100040009F918F918FBF8F911895B39B02C0C49AD7
        :100050001895C498FDCF81E087B986EC86B93699AA
        :10006000FECF84B195B1909361008093600081E8E8
        :1000700087B9369A3699FECF84B195B190936300D3
        :10008000809362006AE585E090E021D085E090E011
        :1000900016D08093640086E090E011D080936500D4
        :1000A00085B7836085BF81E187BB88E085BB80E63B
        :1000B0008ABF8BBF85EA809366007894FFCFE19971
        :1000C000FECF9FBB8EBBE09A99278DB30895262F54
        :1000D000E199FECF1CBA9FBB8EBB2DBB0FB6F89427
        :0E00E000E29AE19A0FBE01960895F894FFCFC0
        :00000001FF
        """;

    // MCUSR saved and cleared, wdt_disable; PB1 = WDRF; a pulse on PB0; wdt_enable(WDTO_15MS); for (;;).
    private const string Wdt = """
        :100000000EC015C014C013C012C011C010C00FC064
        :100010000EC00DC00CC00BC00AC009C008C011241E
        :100020001FBECFE5D2E0DEBFCDBF02D01AC0E8CF01
        :1000300084B714BE0FB6F894A89591B5986191BD98
        :1000400011BC0FBE93E097BB83FDC19AC09AC098C4
        :1000500088E198E00FB6F894A89581BD0FBE91BDD8
        :06006000FFCFF894FFCF72
        :00000001FF
        """;

    // ATTinyCore 1.5.2, 8 MHz internal: pinMode(0, OUTPUT); then PB0 high, delay(100), low, delay(100).
    private const string AttinyCoreBlink = """
        :100000000EC01DC01CC01BC01AC07BC018C017C0CA
        :1000100016C015C014C013C012C011C010C01124E6
        :100020001FBECFE5D2E0DEBFCDBF20E0A0E6B0E04E
        :1000300001C01D92A936B207E1F7ABD0C4C0E0CF32
        :100040003FB7F8948091650090916600A091670099
        :10005000B091680022B708B601FE05C02F3F19F025
        :100060000196A11DB11D3FBFBA2FA92F982F882738
        :10007000BC01CD01620F711D811D911D43E0660F12
        :10008000771F881F991F4A95D1F70895CF92DF9265
        :10009000EF92FF92CF93DF93D3DFEB0184E6C82E7C
        :1000A000D12CE12CF12CCCDF6C1B7D0B683E734016
        :1000B000A0F0C114D104E104F10439F4DF91CF912F
        :1000C000FF90EF90DF90CF90089581E0C81AD1089B
        :1000D000E108F108C851DC4FE6CFC114D104E104B6
        :1000E000F10409F7EBCF9AB59F779ABD811105C04E
        :1000F0008FB7F894C0988FBF08958FB7F894C09ABF
        :10010000FACF1F921FB61F9211242F933F938F9304
        :100110009F93AF93BF938091610090916200A091F3
        :100120006300B09164003091600026E0230F2D370A
        :1001300060F129E8230F0396A11DB11D20936000F3
        :100140008093610090936200A0936300B093640079
        :100150008091650090916600A0916700B091680061
        :100160000196A11DB11D8093650090936600A09338
        :100170006700B0936800BF91AF919F918F913F91BD
        :100180002F911F901FBE1F9018950296A11DB11DA3
        :10019000D5CF83E08ABD83BF789489B7826089BF59
        :1001A00080E48CBD8FEF8DBD87EC80BF86E886B97B
        :1001B0008FB7F894B89A8FBF81E095DF67DF80E052
        :0A01C00092DF64DFF9CFF894FFCF5F
        :00000001FF
        """;

    // ATTinyCore 1.5.2, 8 MHz internal: analogWrite(1, 64) and analogWrite(4, 192) on Timer1 (OCR1C = 255,
    // clk/64: 16,384 cycles); at millis() = 300 analogWrite(1, 200) and analogWrite(4, 10).
    private const string AttinyCorePwm = """
        :100000001DC02CC02BC02AC029C0ACC027C026C030
        :1000100025C024C023C022C021C020C01FC00103AE
        :10002000000004000000000038000000000037005D
        :1000300002020202020201020408102011241FBE63
        :10004000CFE5D2E0DEBFCDBF20E0A0E6B0E001C04A
        :100050001D92A936B207E1F7CDD004C1D1CF90E00F
        :10006000FC01EA5CFF4F2491805D9F4FFC0184916D
        :10007000882399F090E0880F991FFC01E65DFF4FFF
        :10008000A591B491FC01EC5DFF4F859194918FB7E0
        :10009000F894EC91E22BEC938FBF089590E0FC0173
        :1000A000E25EFF4F3491FC01EA5CFF4F2491FC01BA
        :1000B000E05DFF4FE491EE23B9F0332329F03130B6
        :1000C000A1F48AB58F778ABDF0E0EE0FFF1FEC5DDB
        :1000D000FF4FA591B4918FB7611118C0F894EC91BE
        :1000E00020952E232C938FBF0895323019F48AB5B2
        :1000F0008F7DE9CF333021F480B78F7D80BFE4CF8F
        :10010000343011F78CB58F7D8CBDDECFF894EC9137
        :100110002E2BE8CFE82FF0E0E25EFF4FE491E130D4
        :1001200029F48AB580688ABD69BD0895E23029F452
        :100130008AB580628ABD68BD0895E33029F480B72E
        :10014000806280BF6EBD0895E43029F48CB5806272
        :100150008CBD6BBD08956038710514F460E09ECFCE
        :1001600061E0FDCF1F921FB61F9211242F933F9382
        :100170008F939F93AF93BF9380916500909166009A
        :10018000A0916700B09168003091640026E0230FD1
        :100190002D3760F129E8230F0396A11DB11D20938F
        :1001A00064008093650090936600A0936700B0930D
        :1001B00068008091600090916100A0916200B09110
        :1001C00063000196A11DB11D8093600090936100B2
        :1001D000A0936200B0936300BF91AF919F918F9104
        :1001E0003F912F911F901FBE1F9018950296A11D41
        :1001F000B11DD5CF83E08ABD83BF789489B7826073
        :1002000089BF80E48CBD8FEF8DBD87EC80BF86E811
        :1002100086B981E024DF60E470E081E07BDF84E088
        :100220001EDF60EC70E084E075DF2FB7F8948091FA
        :10023000650090916600A0916700B09168002FBFA3
        :100240008C329140A105B10580F381E008DF68ECB4
        :1002500070E081E05FDF84E002DF6AE070E084E06C
        :0802600059DFFFCFF894FFCF36
        :00000001FF
        """;

    private const int TickCycles = 8_000;

    [Test]
    public void Timer0Overflow_TicksEveryMillisecond()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(Tick);
        var pb3 = new PinEdges(tiny, tiny.PortB, 3);

        tiny.RunMilliseconds(95);

        Assert.That(pb3.Edges, Has.Count.EqualTo(9));
        Assert.That(pb3.Intervals(), Has.All.InRange(10 * TickCycles - 4, 10 * TickCycles + 4));
    }

    [Test]
    public void Clkpr_HalvesTheClock_TimeFollows()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(Tick);
        var pb3 = new PinEdges(tiny, tiny.PortB, 3);

        // 100 ms at 8 MHz, then 200 ms at 4 MHz: 10 toggles 10 ms apart, then 10 toggles 20 ms apart
        tiny.RunMilliseconds(305);

        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(4_000_000));
        Assert.That(pb3.Edges, Has.Count.EqualTo(20));
        var start = tiny.Cpu.Cycles;
        tiny.RunMilliseconds(100);
        Assert.That(tiny.Cpu.Cycles - start, Is.InRange(400_000UL, 400_004UL));
    }

    [Test]
    public void FastPwm_BothChannels()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(Pwm);
        var pb0 = new PinEdges(tiny, tiny.PortB, 0);
        var pb1 = new PinEdges(tiny, tiny.PortB, 1);
        var pb4 = new PinEdges(tiny, tiny.PortB, 4);

        tiny.RunMilliseconds(5);

        Assert.Multiple(() =>
        {
            Assert.That(pb0.Duty(1000), Is.EqualTo(64.0 / 256));
            Assert.That(pb1.Duty(1000), Is.EqualTo(192.0 / 256));
            Assert.That(pb0.Periods(1000), Has.All.EqualTo(2048));
            Assert.That(pb1.Periods(1000), Has.All.EqualTo(2048));
            Assert.That(pb4.Duty(1000), Is.EqualTo(49.0 / 200), "set at BOTTOM, cleared at OCR1B");
            Assert.That(pb4.Periods(1000), Has.All.EqualTo(1600));
        });
    }

    [Test]
    public void Adc_Eeprom_Int0_PinChange()
    {
        var tiny = new ATtiny85Simulation();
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
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.High), "INT0 rising edge");
        tiny.PortB.SetPinValue(2, false);
        tiny.RunMicroseconds(10);
        Assert.That(tiny.PortB.GetPinState(0), Is.EqualTo(PinState.High), "falling edge ignored");
        tiny.PortB.SetPinValue(2, true);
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
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(Wdt);
        var boot = new PinEdges(tiny, tiny.PortB, 0);

        // Boots at 0, 80, ..., 400 ms; at 410 ms the last one is running, before its time-out at 416 ms
        tiny.RunMilliseconds(410);

        Assert.That(boot.Rises, Has.Count.EqualTo(6));
        Assert.That(boot.Periods().Select(c => c / 8_000.0), Has.All.InRange(80.0, 80.1), "ms between boots");
        Assert.That(tiny.PortB.GetPinState(1), Is.EqualTo(PinState.High), "WDRF seen after a watchdog reset");
    }

    [Test]
    public void AttinyCore_Blink_Toggles_Every100Ms()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(AttinyCoreBlink);
        var pb0 = new PinEdges(tiny, tiny.PortB, 0);

        tiny.RunMilliseconds(1000);

        Assert.That(pb0.Edges, Has.Count.InRange(10, 11));
        Assert.That(pb0.Intervals().Select(c => c / 8_000.0), Has.All.InRange(99.9, 100.1), "ms between edges");
    }

    [Test]
    public void AttinyCore_AnalogWrite_OnTimer1()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithHex(AttinyCorePwm);
        var pb1 = new PinEdges(tiny, tiny.PortB, 1);
        var pb4 = new PinEdges(tiny, tiny.PortB, 4);

        tiny.RunMilliseconds(250);
        var before = (pb1.Duty(800_000), pb4.Duty(800_000));
        var periodsBefore = pb1.Periods(800_000);
        var switched = tiny.Cpu.Cycles;
        tiny.RunMilliseconds(350);

        Assert.Multiple(() =>
        {
            Assert.That(before.Item1, Is.EqualTo(64.0 / 256).Within(1e-4));
            Assert.That(before.Item2, Is.EqualTo(192.0 / 256).Within(1e-4));
            Assert.That(pb1.Duty(switched + 800_000), Is.EqualTo(200.0 / 256).Within(1e-4));
            Assert.That(pb4.Duty(switched + 800_000), Is.EqualTo(10.0 / 256).Within(1e-4));
            // An edge can show up one cycle late: events run at the end of the instruction in progress
            Assert.That(periodsBefore, Has.All.InRange(16_383, 16_385));
            Assert.That(pb1.Periods(switched + 800_000), Has.All.InRange(16_383, 16_385));
            // analogWrite writes TCCR1 again with the same clock select: the prescaler runs on, the period holds
            Assert.That(pb1.Periods(800_000), Has.All.InRange(16_383, 16_385));
        });
    }
}
