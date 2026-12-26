using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84: a COM setting that the PWM tables call "Reserved" still connects the output compare pin. 11.9.1, COM0B:
/// "If one or both of the COM0B1:0 bits are set, the OC0B output overrides the normal port functionality of the I/O pin it
/// is connected to"; 12.11.1: "If one or both of the COM1B1:0 bit are written to one, the OC1B output overrides the normal
/// port functionality"; 11.6 and 12.7: the port is overridden "if either of the COMnx1:0 bits are set". Tables 11-6 and
/// 11-7 call COM0B = 01 "Reserved"; Tables 12-3 and 12-4 give COM1B = 01 with WGM13 = 1 as "OC1B reserved" (with WGM13 = 0
/// they say "OC1A/OC1B disconnected", which is left alone here). With the timer stopped no match moves the OCnB register,
/// so the pin shows the register (one, set by FOCnB in normal mode) and not PORTA, which is zero.
/// </summary>
[TestFixture]
public class ATtiny84ReservedComSettingOverridesThePortFindingTests
{
    private const ushort DDRA = 0x3A, PORTA = 0x3B;
    private const ushort TCCR0A = 0x50, TCCR0B = 0x53;
    private const ushort TCCR1A = 0x4F, TCCR1B = 0x4E, TCCR1C = 0x42;

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(7)]
    [Description("ATtiny84 11.9.1: \"If one or both of the COM0B1:0 bits are set, the OC0B output overrides the normal port " +
                 "functionality\"; COM0B = 01 (\"Reserved\" in Tables 11-6 and 11-7) puts OC0B, not PORTA7, on PA7")]
    public void ReservedCom0bConnectsOc0b(int mode)
    {
        var s = ATtinyX4Simulation.ATtiny84();
        s.Cpu.WriteData(DDRA, 1 << 7);
        s.Cpu.WriteData(TCCR0A, 0x30);            // normal mode, set OC0B on match
        s.Cpu.WriteData(TCCR0B, 0x40);            // FOC0B: the OC0B register is one
        s.Cpu.WriteData(TCCR0A, 0);
        Assert.That(s.PortA.GetPinState(7), Is.EqualTo(PinState.Low), "precondition: the port's level");
        s.Cpu.WriteData(TCCR0A, (byte)(0x10 | (mode & 3)));
        s.Cpu.WriteData(TCCR0B, (byte)((mode & 4) << 1)); // WGM02, no clock source
        s.RunCycles(10);
        Assert.That(s.PortA.GetPinState(7), Is.EqualTo(PinState.High), "OC0B overrides the port");
    }

    [TestCase(8)]
    [TestCase(9)]
    [TestCase(10)]
    [TestCase(11)]
    [TestCase(14)]
    [TestCase(15)]
    [Description("ATtiny84 12.11.1: \"If one or both of the COM1B1:0 bit are written to one, the OC1B output overrides the normal " +
                 "port functionality\"; COM1B = 01 with WGM13 = 1 (\"OC1B reserved\" in Tables 12-3 and 12-4) puts OC1B, not " +
                 "PORTA5, on PA5")]
    public void ReservedCom1bConnectsOc1b(int mode)
    {
        var s = ATtinyX4Simulation.ATtiny84();
        s.Cpu.WriteData(DDRA, 1 << 5);
        s.Cpu.WriteData(TCCR1A, 0x30);            // normal mode, set OC1B on match
        s.Cpu.WriteData(TCCR1C, 0x40);            // FOC1B: the OC1B register is one
        s.Cpu.WriteData(TCCR1A, 0);
        Assert.That(s.PortA.GetPinState(5), Is.EqualTo(PinState.Low), "precondition: the port's level");
        s.Cpu.WriteData(TCCR1A, (byte)(0x10 | (mode & 3)));
        s.Cpu.WriteData(TCCR1B, (byte)((mode & 0xC) << 1)); // WGM13:12, no clock source
        s.RunCycles(10);
        Assert.That(s.PortA.GetPinState(5), Is.EqualTo(PinState.High), "OC1B overrides the port");
    }
}
