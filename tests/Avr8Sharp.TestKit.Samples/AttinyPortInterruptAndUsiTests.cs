using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Lines of the ATtiny core chapters about the ports, the external and pin change interrupts and the USI, from the second
/// audit of those chapters (ATtiny25/45/85 2586Q, ATtiny24/44/84 8006K, ATtiny13A DS40002307A).
/// </summary>
[TestFixture]
public class AttinyPortInterruptAndUsiTests
{
    const ushort SREG = 0x5F, SPH = 0x5E, SPL = 0x5D;
    const ushort GIMSK = 0x5B, GIFR = 0x5A, MCUCR = 0x55, MCUSR = 0x54;
    const ushort PCMSK = 0x35;
    const ushort PORTB = 0x38, DDRB = 0x37, PINB = 0x36;
    const byte INT0 = 0x40, INTF0 = 0x40, PCIE = 0x20, PCIF = 0x20;

    // SBI A,b: 1001 1010 AAAA Abbb
    private static ushort Sbi(int ioAddress, int bit) => (ushort)(0x9A00 | (ioAddress << 3) | bit);

    static void Advance(AVR8Sharp.Core.Cpu cpu, int cycles)
    {
        cpu.Cycles += (ulong)cycles;
        cpu.Tick();
    }

    [Test(Description = "ATtiny85 9.3.3 INTF0: \"This flag is always cleared when INT0 is configured as a level interrupt.\"")]
    public void Attiny85Intf0ReadsZeroInLevelMode()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(MCUCR, 0x02);             // falling edge
        tiny.PortB.SetPinValue(2, true);
        Advance(cpu, 4);
        tiny.PortB.SetPinValue(2, false);
        Advance(cpu, 4);
        var edge = cpu.ReadData(GIFR);
        cpu.WriteData(MCUCR, 0x00);             // low level
        Advance(cpu, 1);
        Assert.Multiple(() =>
        {
            Assert.That(edge & INTF0, Is.EqualTo(INTF0), "the edge set INTF0");
            Assert.That(cpu.ReadData(GIFR) & INTF0, Is.Zero, "level mode");
        });
    }

    [Test(Description = "ATtiny85 9.2: \"if enabled, the interrupts will trigger even if the INT0 or PCINT[5:0] pins are configured as outputs\"")]
    public void Attiny85PinChangeOnAnOutput()
    {
        var tiny = new ATtiny85Simulation();
        var cpu = tiny.Cpu;
        cpu.WriteData(PCMSK, 0x08);
        cpu.WriteData(GIMSK, PCIE);
        cpu.WriteData(DDRB, 0x08);
        cpu.WriteData(PORTB, 0x08);
        Advance(cpu, 4);
        Assert.That(cpu.ReadData(GIFR) & PCIF, Is.EqualTo(PCIF));
    }

    [Test(Description = "ATtiny85 7.1.3: in power-down \"an external level interrupt on INT0\" wakes the MCU")]
    public void Attiny85Int0LowLevelWakesFromPowerDown()
    {
        var tiny = Sleeper("ldi r16, 0x40\n out 0x3B, r16", "0x30");
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero, "asleep");
        tiny.PortB.SetPinValue(2, false);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.EqualTo(1));
    }

    [Test(Description = "ATtiny85 7.1.2 / Table 7-1: an INT0 edge does not wake the MCU from ADC noise reduction (only the level)")]
    public void Attiny85Int0EdgeDoesNotWakeFromAdcNoiseReduction()
    {
        var tiny = Sleeper("ldi r16, 0x03\n out 0x35, r16\n ldi r16, 0x40\n out 0x3B, r16", "0x2B");
        tiny.PortB.SetPinValue(2, false);
        tiny.RunMilliseconds(1);
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero);
    }

    [Test(Description = "ATtiny85 7.1.3: \"USI start condition interupt\" wakes the MCU from power-down")]
    public void Attiny85UsiStartWakesFromPowerDown()
    {
        // USISR flags cleared, then USICR = USISIE | USIWM1 (two-wire mode)
        var tiny = Sleeper("ldi r16, 0xF0\n out 0x0E, r16\n ldi r16, 0xA0\n out 0x0D, r16", "0x30");
        tiny.PortB.SetPinValue(0, true);
        tiny.PortB.SetPinValue(2, true);
        tiny.RunMilliseconds(1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.Zero, "asleep");
        tiny.PortB.SetPinValue(0, false);  // SDA falls while SCL is high
        tiny.RunMilliseconds(0.1);
        Assert.That(tiny.Cpu.Mmio.Data[17], Is.EqualTo(1));
    }

    static ATtiny85Simulation Sleeper(string setup, string mcucr)
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            rjmp main
            .org 0x02
            reti            ; INT0
            reti            ; PCINT0
            .org 0x1A
            rjmp usi_start
            reti            ; USI_OVF
        usi_start:
            ldi r18, 0x80
            out 0x0E, r18
            reti
        main:
" + setup + @"
            ldi r16, " + mcucr + @"
            out 0x35, r16
            sei
            sleep
            ldi r17, 1
        loop:
            rjmp loop
        ");
        return tiny;
    }

    [Test]
    [Description("22, note 3: SBI USISR,USICNT0 leaves USIOIF set")]
    public void Attiny84SbiOnUsisrLeavesUsioif()
    {
        var cpu = ATtinyX4Simulation.ATtiny84().Cpu;
        cpu.Mmio.Data[0x2E] = 0x40;     // USIOIF
        Opcodes.SBI(cpu, Sbi(0x0E, 0));
        Assert.That(cpu.ReadData(0x2E) & 0x40, Is.EqualTo(0x40));
    }

    [Test]
    [Description("9.3.3 GIFR, INTF0: \"This flag is always cleared when INT0 is configured as a level interrupt\": an edge flag left " +
                 "from the falling edge mode reads 0 once ISC01:0 select the low level")]
    public void Attiny84Intf0ReadsZeroInLevelMode()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(4);
        cpu.WriteData(0x55, 0x02);      // ISC01:0 = 10, falling edge; INT0 masked
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(4);
        Assume.That(cpu.ReadData(0x5A) & 0x40, Is.EqualTo(0x40), "the edge set INTF0");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(4);
        cpu.WriteData(0x55, 0x00);      // low level
        sim.RunCycles(2);
        Assert.That(cpu.ReadData(0x5A) & 0x40, Is.Zero);
    }

    [Test(Description = "GIFR, INTF0: \"This flag is always cleared when INT0 is configured as a level interrupt.\"")]
    public void Attiny13Intf0IsClearedWhenInt0IsALevelInterrupt()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(MCUCR, 0x02);          // ISC01:0 = 10, falling edge; INT0 masked
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(4);
        sim.PortB.SetPinValue(1, false);
        sim.RunCycles(4);
        Assert.That(cpu.ReadData(GIFR) & INTF0, Is.EqualTo(INTF0), "the falling edge set INTF0");
        cpu.WriteData(MCUCR, 0x00);          // low level
        sim.RunCycles(4);
        Assert.That(cpu.ReadData(GIFR) & INTF0, Is.Zero, "always cleared in the level mode");
    }

    [Test(Description = "GIFR, INTF0: with INT0 a level interrupt, a low pin does not set INTF0")]
    public void Attiny13LowLevelDoesNotSetIntf0()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(4);
        sim.PortB.SetPinValue(1, false);
        sim.RunCycles(8);
        Assert.That(cpu.ReadData(GIFR) & INTF0, Is.Zero);
    }

    [Test(Description = "PCMSK of the ATtiny13A is I/O 0x15 (data 0x35) per the register description, but the register summary and MCUCR " +
                        "both sit at 0x35: the preset puts PCMSK at data 0x35, MCUCR's address. Check that MCUCR and PCMSK are separate registers.")]
    public void Attiny13PcmskAndMcucrAreSeparate()
    {
        var sim = new ATtiny13Simulation();
        sim.Cpu.WriteData(0x35, 0x01);   // PCMSK = PCINT0
        Assert.That(sim.Cpu.ReadData(0x55), Is.Zero, "MCUCR untouched");
    }

    [Test(Description = "GIFR: INTF0 and PCIF are each cleared by writing a logical one to them, and only that one")]
    public void Attiny13GifrFlagsClearSeparately()
    {
        var sim = new ATtiny13Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(MCUCR, 0x03);   // INT0 rising
        cpu.WriteData(0x35, 0x02);    // PCMSK: PCINT1 (PB1)
        sim.PortB.SetPinValue(1, true);
        sim.RunCycles(8);
        Assert.That(cpu.ReadData(GIFR), Is.EqualTo(0x60), "both flags");
        cpu.WriteData(GIFR, 0x40);
        Assert.That(cpu.ReadData(GIFR), Is.EqualTo(0x20), "INTF0 cleared, PCIF kept");
        cpu.WriteData(GIFR, 0x20);
        Assert.That(cpu.ReadData(GIFR), Is.Zero);
    }
}
