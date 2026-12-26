using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The 16-bit Timer/Counter1 and the 8-bit Timer/Counter0 of the ATtiny84 against the sentences of its datasheet
/// (12.5, 12.10, 12.11.3) that the ATmega328P's timer chapters share.
/// </summary>
[TestFixture]
public class ATtinyX4TimerTests
{
    const int TCCR1C = 0x42;
    const int FOC1A = 1 << 7;
    const int FOC1B = 1 << 6;
    const int TCNT1L = 0x4C;
    const int TCNT1H = 0x4D;
    const int OCR1AL = 0x4A;
    const int OCR1AH = 0x4B;
    const int ICR1L = 0x44;
    const int ICR1H = 0x45;
    const int TCCR1B = 0x4E;
    const int WGM13 = 1 << 4;
    const int WGM12 = 1 << 3;

    private static int Read16(ATtinyX4Simulation tiny, int low)
    {
        var l = tiny.Cpu.ReadData((ushort)low);
        return (tiny.Cpu.ReadData((ushort)(low + 1)) << 8) | l;
    }

    [Test(Description = "ATtiny84 12.11.3 TCCR1C: \"The FOC1A/FOC1B bits are always read as zero.\"")]
    public void Foc1BitsReadAsZero()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(TCCR1C, FOC1A | FOC1B);
        Assert.That(tiny.Cpu.ReadData(TCCR1C), Is.Zero);
    }

    [Test(Description = "ATtiny84 12.10: \"The same temporary register is shared between all 16-bit registers within each " +
                        "16-bit timer ... When the low byte of a 16-bit register is read by the CPU, the high byte of the " +
                        "16-bit register is copied into the temporary register\"; OCR1x \"does not involve using the " +
                        "temporary register\" when read, and ICR1H reads TEMP")]
    public void SharedTempRegister()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(TCNT1H, 0x12);
        tiny.Cpu.ReadData(TCNT1L);             // TCNT1 = 0x0000: TEMP = 0x00
        tiny.Cpu.WriteData(TCNT1L, 0x34);
        tiny.Cpu.WriteData(OCR1AH, 0x56);      // TEMP only
        tiny.Cpu.WriteData(ICR1H, 0x78);       // TEMP only
        Assert.Multiple(() =>
        {
            Assert.That(Read16(tiny, TCNT1L), Is.EqualTo(0x0034));
            Assert.That(Read16(tiny, OCR1AL), Is.Zero);
            Assert.That(Read16(tiny, ICR1L), Is.Zero);
        });
    }

    [Test(Description = "ATtiny84 12.5: \"The ICR1 Register can only be written when using a Waveform Generation mode " +
                        "that utilizes the ICR1 Register for defining the counter's TOP value.\"")]
    public void Icr1WrittenOnlyWhenIcrIsTop()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(ICR1H, 0x03);
        tiny.Cpu.WriteData(ICR1L, 0xE7);
        Assert.That(Read16(tiny, ICR1L), Is.Zero, "mode 0");

        tiny.Cpu.WriteData(TCCR1B, WGM13 | WGM12); // mode 12, CTC with ICR1 as TOP
        tiny.Cpu.WriteData(ICR1H, 0x03);
        tiny.Cpu.WriteData(ICR1L, 0xE7);
        Assert.That(Read16(tiny, ICR1L), Is.EqualTo(999), "mode 12");
    }

    [Test(Description = "ATtiny84 12.8.5, Table 12-5 mode 9 (PWM, Phase & Freq. Correct, TOP = OCR1A, Update of OCR1x at " +
                        "BOTTOM): \"The Timer/Counter Overflow Flag (TOV1) is set at the same timer clock cycle as the OCR1x " +
                        "Registers are updated with the double buffer value (at BOTTOM).\" The counter sits at BOTTOM, so the " +
                        "buffered OCR1A = 10 is loaded on the next timer clock and the counter then counts up to it.")]
    public void BufferedTopIsLoadedAtBottomFromTheResetState()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(0x4F, 0x01);          // WGM11:10 = 01
        cpu.WriteData(0x4E, 0x10 | 0x01);   // WGM13 = 1, WGM12 = 0: mode 9; clk/1
        cpu.WriteData(0x4B, 0);
        cpu.WriteData(0x4A, 10);            // into the buffer: the update is at BOTTOM

        var max = 0;
        for (var i = 0; i < 100; i++)
        {
            tiny.RunCycles(1);
            var low = cpu.ReadData(0x4C);
            max = Math.Max(max, low | (cpu.ReadData(0x4D) << 8));
        }

        Assert.Multiple(() =>
        {
            Assert.That(max, Is.EqualTo(10), "the counter runs between BOTTOM and the new TOP");
            Assert.That(cpu.ReadData(0x2B) & 0x01, Is.EqualTo(0x01), "TOV1 with the update at BOTTOM");
        });
    }

    // Every mode with a variable TOP but CTC, from the reset state: Timer/Counter1 with OCR1A or ICR1 as TOP, and
    // Timer/Counter0 with OCR0A
    [TestCase(1, 0x01, 0x10, false, TestName = "TopZeroMode9")]
    [TestCase(1, 0x00, 0x10, true, TestName = "TopZeroMode8")]
    [TestCase(1, 0x03, 0x10, false, TestName = "TopZeroMode11")]
    [TestCase(1, 0x02, 0x10, true, TestName = "TopZeroMode10")]
    [TestCase(1, 0x03, 0x18, false, TestName = "TopZeroMode15")]
    [TestCase(1, 0x02, 0x18, true, TestName = "TopZeroMode14")]
    [TestCase(0, 0x01, 0x08, false, TestName = "TopZeroTimer0Mode5")]
    [TestCase(0, 0x03, 0x08, false, TestName = "TopZeroTimer0Mode7")]
    [Description("ATtiny84: with TOP = 0 the counter stays at BOTTOM with TOVn and the flag of TOP on each timer clock, " +
                 "and runs up to the TOP written")]
    public void TopZeroHoldsAtBottomAndTakesTheTopWritten(int timer, int wgmA, int wgmB, bool icrTop)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        ushort tccra = timer == 1 ? (ushort)0x4F : (ushort)0x50, tccrb = timer == 1 ? (ushort)0x4E : (ushort)0x53;
        ushort tifr = timer == 1 ? (ushort)0x2B : (ushort)0x58, tcnt = timer == 1 ? (ushort)0x4C : (ushort)0x52;
        int Tcnt() { var l = cpu.ReadData(tcnt); return timer == 1 ? l | cpu.ReadData((ushort)(tcnt + 1)) << 8 : l; }

        cpu.WriteData(tccra, (byte)wgmA);
        cpu.WriteData(tccrb, (byte)(wgmB | 1));
        tiny.RunCycles(5);
        Assert.Multiple(() =>
        {
            Assert.That(Tcnt(), Is.Zero, "held at BOTTOM");
            Assert.That(cpu.Mmio.Data[tifr] & 3, Is.EqualTo(3), "TOV and the compare flag of channel A at 0");
            if (timer == 1) Assert.That(cpu.Mmio.Data[tifr] & 0x20, Is.EqualTo(icrTop ? 0x20 : 0), "ICF1");
        });

        cpu.WriteData(tifr, 0xff);
        var top = timer == 0 ? (ushort)0x56 : icrTop ? (ushort)0x44 : (ushort)0x4A;
        if (timer == 1) cpu.WriteData((ushort)(top + 1), 0);
        cpu.WriteData(top, 10);
        var max = 0;
        for (var i = 0; i < 100; i++)
        {
            tiny.RunCycles(1);
            max = Math.Max(max, Tcnt());
        }
        Assert.That(max, Is.EqualTo(10));
    }

    [Test(Description = "ATtiny84: a TCNT1 write while counting down in phase correct PWM leaves the direction (12.6.3: " +
                        "\"do not write the TCNT1 value equal to BOTTOM when the counter is downcounting\")")]
    public void PhaseCorrectTcnt1WriteKeepsCountingDown()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.Cpu.WriteData(0x4F, 0x01);         // mode 1: phase correct 8-bit
        tiny.Cpu.WriteData(0x4E, 0x01);
        while (Read16(tiny, TCNT1L) != 0xff) tiny.RunCycles(1);
        tiny.RunCycles(2);
        Assert.That(Read16(tiny, TCNT1L), Is.EqualTo(0xfd), "counting down from TOP");
        tiny.Cpu.WriteData(TCNT1H, 0);
        tiny.Cpu.WriteData(TCNT1L, 100);
        tiny.RunCycles(2);
        Assert.That(Read16(tiny, TCNT1L), Is.EqualTo(99));
    }
}

/// <summary>
/// The OCnx register of the ATtinies' Timer/Counter0 and of the ATtiny84's Timer/Counter1: "If a system reset occur, the
/// OC0x Register is reset to 0", "The OC0x Registers keep their values even when changing between Waveform Generation
/// modes", and COM0x = 0 means "no action on the OC0x Register" (ATtiny85 11.5.3, 11.6; ATtiny13A and ATtiny84 the same).
/// </summary>
[TestFixture]
public class ATtinyOcRegisterTests
{
    const ushort DDRA = 0x3A, PORTA = 0x3B, DDRB = 0x37, PORTB = 0x38;

    private static void Check(AVR8Sharp.Core.Cpu cpu, GpioPort port, byte pin, ushort ddr, ushort portReg,
        ushort tccra, byte comSet, byte comClear, ushort focRegister, byte foc)
    {
        cpu.WriteData(portReg, (byte)(1 << pin));
        cpu.WriteData(ddr, (byte)(1 << pin));
        cpu.WriteData(tccra, comSet);                         // set on match, no match yet
        Assert.That(port.GetPinState(pin), Is.EqualTo(PinState.Low), "OC = 0 after the reset, whatever PORT says");

        cpu.WriteData(focRegister, foc);                      // OC = 1
        Assert.That(port.GetPinState(pin), Is.EqualTo(PinState.High));
        cpu.WriteData(portReg, 0);
        cpu.WriteData(tccra, 0);                              // the port's pin again
        Assert.That(port.GetPinState(pin), Is.EqualTo(PinState.Low));
        cpu.WriteData(tccra, comClear);                       // clear on match, no match yet
        Assert.That(port.GetPinState(pin), Is.EqualTo(PinState.High), "OC kept its value while COM was 0");
    }

    [Test(Description = "ATtiny84 Timer/Counter0, OC0A on PB2")]
    public void ATtiny84Timer0() { var t = ATtinyX4Simulation.ATtiny84(); Check(t.Cpu, t.PortB, 2, DDRB, PORTB, 0x50, 0xC0, 0x80, 0x53, 0x80); }

    [Test(Description = "ATtiny84 Timer/Counter1, OC1A on PA6 (12.6.3, 12.7: \"The OC1x Register keeps its value\")")]
    public void ATtiny84Timer1() { var t = ATtinyX4Simulation.ATtiny84(); Check(t.Cpu, t.PortA, 6, DDRA, PORTA, 0x4F, 0xC0, 0x80, 0x42, 0x80); }

    [Test(Description = "ATtiny85 Timer/Counter0, OC0A on PB0")]
    public void ATtiny85Timer0() { var t = new ATtiny85Simulation(); Check(t.Cpu, t.PortB, 0, DDRB, PORTB, 0x4A, 0xC0, 0x80, 0x53, 0x80); }

    [Test(Description = "ATtiny13A Timer/Counter0, OC0A on PB0")]
    public void ATtiny13Timer0() { var t = new ATtiny13Simulation(); Check(t.Cpu, t.PortB, 0, DDRB, PORTB, 0x4F, 0xC0, 0x80, 0x53, 0x80); }
}

/// <summary>
/// An edge on T0 (PB2) of the ATtiny85 just before and just after the TCCR0B write that selects the external clock:
/// "The synchronization and edge detector logic introduces a delay of 2.5 to 3.5 system clock cycles from an edge has
/// been applied to the T0 pin to the counter is updated" (ATtiny85 11.3.3, Figure 11-2): the synchroniser runs
/// whatever CS02:0 selects, so both edges reach a counter that takes them.
/// </summary>
[TestFixture]
public class ATtiny85T0SelectTests
{
    [TestCase(-1, TestName = "EdgeOneCycleBeforeTheWriteCounts")]
    [TestCase(1, TestName = "EdgeOneCycleAfterTheWriteCounts")]
    public void EdgeAroundTheWriteThatSelectsT0(int offset)
    {
        var tiny = new ATtiny85Simulation();
        tiny.RunCycles(100);
        if (offset < 0) { tiny.PortB.SetPinValue(2, true); tiny.RunCycles(1); }
        tiny.Cpu.WriteData(0x53, 7);           // TCCR0B: T0, rising edge
        if (offset > 0) { tiny.RunCycles(1); tiny.PortB.SetPinValue(2, true); }
        tiny.RunCycles(10);
        Assert.That(tiny.Cpu.ReadData(0x52), Is.EqualTo(1));   // TCNT0
    }
}
