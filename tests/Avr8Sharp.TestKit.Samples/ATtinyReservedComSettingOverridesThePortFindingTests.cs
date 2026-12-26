using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// A COM0x setting that the PWM tables call "Reserved" still connects OC0x to its pin. The register's own description:
/// "If one or both of the COM0B[1:0] bits are set, the OC0B output overrides the normal port functionality of the I/O pin
/// it is connected to" (ATtiny13A 11.9.1; ATtiny85 11.9.2: "if any of the COM0B[1:0] bits are set"), and 11.6: "The
/// general I/O port function is overridden by the Output Compare (OC0x) from the Waveform Generator if either of the
/// COM0x[1:0] bits are set ... The port override function is independent of the Waveform Generation mode". The "Reserved"
/// row (ATtiny13A Tables 11-6 and 11-7 for COM0B = 01; ATtiny85 Tables 11-3 and 11-4 for COM0A = 01 and COM0B = 01) gives
/// the waveform generator no action and says nothing of the pin; unlike the ATtiny13A's COM0A = 01 with WGM02 = 0, which
/// its tables call "Normal Port Operation, OC0A Disconnected". With the timer stopped no compare match can move the OC0x
/// register, so the pin shows the register's value (one, set by FOC0x in normal mode, kept across the change of mode,
/// 11.5.3) and not PORTB, which is zero.
/// </summary>
public abstract class ATtinyReservedComSettingOverridesThePortFinding
{
    protected const ushort DDRB = 0x37, PORTB = 0x38, TCCR0B = 0x53;
    protected abstract AvrTestSimulation New();
    protected abstract ushort TCCR0A { get; }
    protected GpioPort Port(AvrTestSimulation s) => s switch { ATtiny85Simulation t => t.PortB, ATtiny13Simulation t => t.PortB, _ => null! };

    protected void PinShowsTheRegister(int mode, int bit)
    {
        var s = New();
        var com = bit == 0 ? 6 : 4;
        s.Cpu.WriteData(DDRB, (byte)(1 << bit));
        s.Cpu.WriteData(TCCR0A, (byte)(3 << com));              // normal mode, set on match
        s.Cpu.WriteData(TCCR0B, (byte)(bit == 0 ? 0x80 : 0x40)); // FOC0x: the OC0x register is one
        s.Cpu.WriteData(TCCR0A, 0);                             // disconnected: the pin is PORTB, zero
        Assert.That(Port(s).GetPinState((byte)bit), Is.EqualTo(PinState.Low), "precondition: the port's level");
        s.Cpu.WriteData(TCCR0A, (byte)((1 << com) | (mode & 3)));
        s.Cpu.WriteData(TCCR0B, (byte)((mode & 4) << 1));       // WGM02, no clock source
        s.RunCycles(10);
        Assert.That(Port(s).GetPinState((byte)bit), Is.EqualTo(PinState.High), "OC0x overrides the port");
    }

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(7)]
    [Description("ATtiny13A 11.9.1 / ATtiny85 11.9.2 COM0B: \"If one or both [any] of the COM0B[1:0] bits are set, the OC0B output " +
                 "overrides the normal port functionality\"; 11.6: \"The port override function is independent of the Waveform " +
                 "Generation mode\": COM0B = 01 (\"Reserved\" in the PWM tables) puts OC0B, not PORTB1, on PB1")]
    public void ReservedCom0bConnectsOc0b(int mode) => PinShowsTheRegister(mode, 1);
}

[TestFixture]
public class ATtiny13ReservedComSettingOverridesThePortFindingTests : ATtinyReservedComSettingOverridesThePortFinding
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
    protected override ushort TCCR0A => 0x4F;
}

[TestFixture]
public class ATtiny85ReservedComSettingOverridesThePortFindingTests : ATtinyReservedComSettingOverridesThePortFinding
{
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
    protected override ushort TCCR0A => 0x4A;

    [TestCase(1)]
    [TestCase(3)]
    [Description("ATtiny85 11.9.2: \"If any of the COM0A[1:0] bits are set, the OC0A output overrides the normal port " +
                 "functionality\"; Tables 11-3 and 11-4 call COM0A = 01 \"Reserved\" and the text gives the toggle only \"if the " +
                 "WGM02 bit is set\": with WGM02 = 0 (modes 1 and 3) PB0 shows OC0A, not PORTB0")]
    public void ReservedCom0aWithoutWgm02ConnectsOc0a(int mode) => PinShowsTheRegister(mode, 0);
}
