using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// COM1A1:0 = 01 in the dual-slope modes with WGM13 = 1 and ICR1 as TOP (modes 8 and 10) on the ATtiny84. Its Table
/// 12-4 gives the toggle for "WGM13=1"; the ATmega328P and ATmega2560 tables for the same timer say "WGM13:0 = 9 or 11".
/// </summary>
[TestFixture]
public class ATtiny84Com1a01DualSlopeTests
{
    const ushort TCCR1A = 0x4F, TCCR1B = 0x4E, OCR1AL = 0x4A, OCR1AH = 0x4B, ICR1L = 0x44, ICR1H = 0x45, DDRA = 0x3A;

    [TestCase(0x00, TestName = "Mode8_PhaseAndFrequencyCorrect_IcrTop")]
    [TestCase(0x02, TestName = "Mode10_PhaseCorrect_IcrTop")]
    [Description("ATtiny84 12.11.1 Table 12-4 (Phase Correct and Phase & Frequency Correct PWM), COM1A1:0 = 01: " +
                 "\"WGM13=0: Normal port operation, OC1A/OC1B disconnected. WGM13=1: Toggle OC1A on Compare Match, OC1B " +
                 "reserved.\" With WGM13 = 1 and ICR1 as TOP, OC1A (PA6) toggles on the OCR1A matches.")]
    public void Com1a01TogglesOc1a(int wgm11)
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(DDRA, 1 << 6);
        cpu.WriteData(TCCR1A, (byte)(0x40 | wgm11));  // COM1A1:0 = 01
        cpu.WriteData(TCCR1B, 0x10);                  // WGM13 = 1, stopped
        cpu.WriteData(ICR1H, 0);
        cpu.WriteData(ICR1L, 20);
        cpu.WriteData(OCR1AH, 0);
        cpu.WriteData(OCR1AL, 5);
        cpu.WriteData(TCCR1B, 0x10 | 0x01);

        var high = false;
        for (var i = 0; i < 100; i++)
        {
            tiny.RunCycles(1);
            high |= tiny.PortA.GetPinState(6) == PinState.High;
        }

        Assert.That(high, Is.True, "OC1A toggled at least once");
    }

    [Test(Description = "ATtiny84 Table 12-4, COM1x1:0 = 01, \"WGM13=1: Toggle OC1A on Compare Match, OC1B reserved\": no compare " +
                        "action for OC1B, and 12.11.1: \"If one or both of the COM1B1:0 bit are written to one, the OC1B output " +
                        "overrides the normal port functionality of the I/O pin it is connected to\". PA5 shows the OC1B register, " +
                        "zero from the reset, not PORTA5")]
    public void Com1b01WithWgm13ShowsTheOc1bRegister()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        var cpu = tiny.Cpu;
        cpu.WriteData(DDRA, 1 << 5);
        cpu.WriteData(0x3B, 1 << 5);                  // PORTA5
        cpu.WriteData(TCCR1A, 0x10);                  // COM1B1:0 = 01, mode 8
        cpu.WriteData(TCCR1B, 0x10);
        cpu.WriteData(ICR1H, 0);
        cpu.WriteData(ICR1L, 20);
        cpu.WriteData(0x49, 0);
        cpu.WriteData(0x48, 5);                       // OCR1B
        cpu.WriteData(TCCR1B, 0x10 | 0x01);
        for (var i = 0; i < 100; i++)
        {
            tiny.RunCycles(1);
            Assert.That(tiny.PortA.GetPinState(5), Is.EqualTo(PinState.Low));
        }
    }
}
