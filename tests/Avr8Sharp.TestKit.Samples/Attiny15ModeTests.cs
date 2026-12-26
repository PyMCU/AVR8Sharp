using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 in ATtiny15 compatibility mode, ATtiny25/45/85 datasheet chapter 13 "8-bit Timer/Counter1 in ATtiny15
/// Mode", 6.1.6 and the clock source section: "The ATtiny15 compatibility mode is selected by writing the code "0011"
/// to the CKSEL fuses (if any other code is written, the Timer/Counter1 is working in normal mode). When selected the
/// ATtiny15 compatibility mode provides an ATtiny15 backward compatible prescaler and Timer/Counter." The RC
/// oscillator runs at 6.4 MHz, "always divided by four", a 1.6 MHz system clock, and the PLL gives 25.6 MHz: sixteen
/// fast clocks to a CPU cycle.
/// </summary>
[TestFixture]
public class Attiny15ModeTests
{
    const ushort TCCR1 = 0x50;
    const ushort TCNT1 = 0x4f;
    const ushort OCR1A = 0x4e;
    const ushort OCR1B = 0x4b;
    const ushort OCR1C = 0x4d;
    const ushort DDRB = 0x37;
    const byte PWM1A = 1 << 6;
    const byte COM1A1 = 1 << 5;
    const ushort TIFR = 0x58;
    const ushort PLLCSR = 0x47;
    const ushort CLKPR = 0x46;
    const byte LSM = 1 << 7;
    const byte PCKE = 1 << 2;
    const byte PLLE = 1 << 1;
    const byte PLOCK = 1 << 0;
    const byte OCF1B = 1 << 5;

    // The factory low fuse 0x62 with CKDIV8 unprogrammed is 0xE2; CKSEL = 0011 makes it 0xE3
    private static ATtiny85Simulation Tiny(int cksel = 3)
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithFrequency(1_600_000);
        tiny.SelfProgramming.LowFuse = (byte)(0xe0 | cksel);
        return tiny;
    }

    private static int Tcnt1(ATtiny85Simulation tiny) => tiny.Cpu.ReadData(TCNT1);

    // Table 13-5, "Timer/Counter1 Prescale Select": PCK, PCK/2, PCK/4, PCK/8, then CK, CK/2 ... CK/1024
    private static IEnumerable<TestCaseData> ClockSelect()
    {
        for (var cs = 1; cs <= 15; cs++)
        {
            // CPU cycles per 64 counts: PCK is 16 counts per cycle
            var cycles = cs <= 4 ? 64L * (1 << (cs - 1)) / 16 : 64L << (cs - 5);
            var name = cs <= 4 ? cs == 1 ? "PCK" : $"PCK/{1 << (cs - 1)}" : cs == 5 ? "CK" : $"CK/{1 << (cs - 5)}";
            yield return new TestCaseData(cs, cycles).SetName($"ClockSelect{cs}Is{name.Replace("/", "Over")}");
        }
    }

    [TestCaseSource(nameof(ClockSelect))]
    public void ClockSelectTable(int cs, long cycles)
    {
        var tiny = Tiny();
        tiny.Cpu.WriteData(TCCR1, (byte)cs);
        tiny.RunCycles(100_000);
        var before = Tcnt1(tiny);
        tiny.RunCycles(cycles);
        Assert.That((Tcnt1(tiny) - before) & 0xff, Is.EqualTo(64), $"counts in {cycles} cycles");
    }

    [Test(Description = "PCKE and PLLE always set, PLOCK within 100 us, and writes change nothing (no low speed mode)")]
    public void PllcsrInTheMode()
    {
        var tiny = Tiny();
        Assert.That(tiny.Cpu.ReadData(PLLCSR), Is.EqualTo(PCKE | PLLE), "before the lock");
        tiny.RunCycles(160); // 100 us at 1.6 MHz
        Assert.That(tiny.Cpu.ReadData(PLLCSR), Is.EqualTo(PCKE | PLLE | PLOCK), "locked");
        tiny.Cpu.WriteData(PLLCSR, 0);
        Assert.That(tiny.Cpu.ReadData(PLLCSR), Is.EqualTo(PCKE | PLLE | PLOCK), "written 0");
        tiny.Cpu.WriteData(PLLCSR, LSM | PCKE | PLLE);
        Assert.That(tiny.Cpu.ReadData(PLLCSR) & LSM, Is.Zero, "LSM");
    }

    [Test(Description = "Neither writing to CLKPR nor programming CKDIV8 has any effect on the system clock")]
    public void ClkprAndCkdiv8HaveNoEffect()
    {
        var tiny = Tiny();
        tiny.Cpu.WriteData(CLKPR, 0x80);
        tiny.Cpu.WriteData(CLKPR, 0x03);
        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(1_600_000u), "CLKPR = /8 written");
        tiny.SelfProgramming.LowFuse = 0x63; // CKDIV8 programmed, CKSEL = 0011
        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(1_600_000u), "CKDIV8 programmed");
        tiny.SelfProgramming.LowFuse = 0x62; // CKDIV8 programmed, CKSEL = 0010: the prescaler is back
        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(200_000u), "out of the mode with CKDIV8");
    }

    [Test(Description = "Only OCR1A compares in the mode: an OCR1B match sets no OCF1B")]
    public void NoChannelB()
    {
        var tiny = Tiny();
        tiny.Cpu.WriteData(OCR1B, 10);
        tiny.Cpu.WriteData(TCCR1, 5); // CK
        tiny.RunCycles(1000);
        Assert.That(tiny.Cpu.ReadData(TIFR) & OCF1B, Is.Zero);
    }

    [Test(Description = "Every other CKSEL leaves Timer/Counter1 in normal mode: PLLCSR reads 0, CS1 = 0101 is CK/16")]
    public void OtherCkselIsNormalMode([Values(0, 1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15)] int cksel)
    {
        var tiny = Tiny(cksel);
        tiny.Cpu.WriteData(TCCR1, 5);
        tiny.RunCycles(100_000);
        var before = Tcnt1(tiny);
        tiny.RunCycles(16 * 64);
        Assert.Multiple(() =>
        {
            // "If PLL is selected as a system clock source the value for this bit [PLLE] is always 1", and the PLL is
            // locked once the CPU runs (PLOCK)
            Assert.That(tiny.Cpu.ReadData(PLLCSR), Is.EqualTo(cksel == 1 ? PLLE | PLOCK : 0), "PLLCSR");
            Assert.That((Tcnt1(tiny) - before) & 0xff, Is.EqualTo(64), "CK/16");
        });
    }

    // avr-gcc 8.5 -Os for the ATtiny85:
    //   DDRB = _BV(PB1); OCR1C = 99; OCR1A = 49;
    //   TCCR1 = _BV(PWM1A) | _BV(COM1A1) | _BV(CS12);   // CS1 = 0100: PCK/8 in ATtiny15 mode, CK/8 otherwise
    //   for (;;) {}
    private const string Pwm = """
        :100000000EC015C014C013C012C011C010C00FC064
        :100010000EC00DC00CC00BC00AC009C008C011241E
        :100020001FBECFE5D2E0DEBFCDBF02D00AC0E8CF11
        :1000300082E087BB83E68DBD81E38EBD84E680BF11
        :06004000FFCFF894FFCF92
        :00000001FF
        """;

    [TestCase(3, 50, TestName = "PwmPeriodWithCksel0011IsPckOver8")]
    [TestCase(2, 800, TestName = "PwmPeriodWithCksel0010IsCkOver8")]
    public void FirmwarePwmPeriod(int cksel, long period)
    {
        var tiny = Tiny(cksel);
        tiny.WithHex(Pwm);
        var oc1a = new PinEdges(tiny, tiny.PortB, 1);
        tiny.RunCycles(20 * period);
        // 100 counts of OCR1C = 99: at PCK/8 two counts a cycle, at CK/8 one count every eight
        Assert.That(oc1a.Periods(5 * (ulong)period).Distinct(), Is.EqualTo(new[] { period }));
    }

    [Test(Description = "\"neither writing to CLKPR, nor programming the CKDIV8 fuse has any effect on the system clock\": the reset time-out, counted in CPU cycles, is the same with CKDIV8 programmed or not")]
    public void Ckdiv8DoesNotShortenTheResetTimeOut()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithFrequency(1_600_000);
        tiny.SelfProgramming.LowFuse = 0xe3; // CKSEL = 0011, CKDIV8 unprogrammed
        var unprogrammed = tiny.Cpu.ResetDelayCycles;
        tiny.SelfProgramming.LowFuse = 0x63; // CKSEL = 0011, CKDIV8 programmed
        Assert.That(tiny.Clock!.Frequency, Is.EqualTo(1_600_000u), "the clock is undivided");
        Assert.That(tiny.Cpu.ResetDelayCycles, Is.EqualTo(unprogrammed));
        // The wake-up start-up time is divided by the prescaler in force, which the mode keeps at 1
        Assert.That(tiny.Clock.Prescaler, Is.EqualTo(1), "prescaler");
    }

    // 13.2.1: D = ((OCR1A + 1) x TTCK1 - TPCK) / ((OCR1C + 1) x TTCK1), TPCK = 1/16 CPU cycle in the mode.
    // CS1 = 1000 is CK/8 (Table 13-5): with OCR1C = 3 and OCR1A = 1 a period is 32 cycles, high for
    // 2 x 8 - 1/16 = 15.94 cycles: 15 or 16 whole cycles sampled per period.
    [Test(Description = "13.2.1 Timer/Counter1 in PWM Mode (ATtiny15 mode): \"The duty cycle of the PWM waveform can be calculated using the following equation: D = ((OCR1A + 1) x TTCK1 - TPCK) / ((OCR1C + 1) x TTCK1)\"")]
    public void Attiny15PwmDutyCycleAtCkOver8()
    {
        var tiny = Tiny(3);
        tiny.WithFrequency(1_600_000);
        tiny.Cpu.WriteData(DDRB, 1 << 1);
        tiny.Cpu.WriteData(OCR1C, 3);
        tiny.Cpu.WriteData(OCR1A, 1);
        tiny.Cpu.WriteData(TCCR1, PWM1A | COM1A1 | 8);
        tiny.RunCycles(1000);
        const int periods = 20;
        var high = 0;
        for (var i = 0; i < 32 * periods; i++)
        {
            tiny.RunCycles(1);
            if (tiny.PortB.GetPinState(1) == PinState.High) high++;
        }
        Assert.That(high, Is.InRange(15 * periods, 16 * periods), "cycles high in 20 periods of 32");
    }
}
