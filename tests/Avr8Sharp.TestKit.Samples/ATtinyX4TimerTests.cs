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
