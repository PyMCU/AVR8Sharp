using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit3M2560C_PortOverrideTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), 13.3.5 to 13.3.11 and 13.4 on the Mega preset: the signals of the override tables of ports E to L
/// and the register lines that the earlier citations left unpinned (fifth audit, second round).
/// </summary>
[TestFixture]
public class Audit5M2560D3_PortRowsEToLTests
{
    [TestCase('E', 5, "0x6A=0C 0x3D=20", Description = "Table 13-16 PE5 with INT5 enabled and no compare output: PUOE, PUOV, DDOE, DDOV, PVOE 0, DIEOE (INT5 ENABLE) leaves the input on")]
    [TestCase('E', 4, "0x6A=03 0x3D=10", Description = "Table 13-16 PE4 with INT4 enabled and no compare output: PUOE, PUOV, DDOE, DDOV, PVOE 0")]
    [TestCase('F', 0, "0x7C=40 0x7A=80", Description = "Table 13-20 PF0 with the ADC enabled on channel 0 (DIDR0 clear): every row 0")]
    [TestCase('J', 4, "0x6C=20 0x68=02", Description = "Table 13-28 PJ4 with PCINT13 enabled: PUOE..PVOV 0")]
    [TestCase('K', 4, "0x6D=10 0x68=04", Description = "Table 13-31 PK4 with PCINT20 enabled: PUOE..PVOV 0")]
    public void PlainPinsWithTheFunctionActive(char port, int pin, string activation) => PlainIo(port, pin, activation);

    // Port, PCMSK, PCIF bit, and for each pin the PCMSK bit of its PCINT (0 where the pin has none)
    [TestCase('J', 0x6C, 1, new[] { 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0x00 },
        Description = "Table 13-27 and 13.3.9: PJ0 PCINT9, PJ1 PCINT10, PJ2 PCINT11, PJ3 to PJ6 PCINT12 to PCINT15, PJ7 none; Tables 13-28/13-29 DI = PCINTn INPUT")]
    [TestCase('K', 0x6D, 2, new[] { 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80 },
        Description = "Table 13-30 and 13.3.10: PK7:0 are PCINT23:16; Tables 13-31/13-32 DI = PCINTn INPUT")]
    public void EachPinChangeSourceIsItsOwnPin(char port, int pcmsk, int pcif, int[] bits)
    {
        for (var pin = 0; pin < 8; pin++) {
            if (bits[pin] == 0) continue;
            var m = new ArduinoMegaSimulation();
            Write(m, $"0x{pcmsk:X}={bits[pin]:X2} 0x3B=07");
            // Every other pin of the port, and PE0 (PCMSK1 bit 0), changes without a flag
            for (byte other = 0; other < 8; other++)
                if (other != pin) { Port(m, port).SetPinValue(other, true); m.RunCycles(4); }
            m.PortE.SetPinValue(0, true);
            m.RunCycles(4);
            Assert.That(m.Data[0x3B], Is.Zero, $"P{port}{pin}: the other pins set no flag");
            Port(m, port).SetPinValue((byte)pin, true);
            m.RunCycles(4);
            Assert.That(m.Data[0x3B], Is.EqualTo(1 << pcif), $"P{port}{pin} sets PCIF{pcif}");
        }
        // PJ7 has none: with all of PCMSK1 set it sets no flag
        if (port == 'J') {
            var m = new ArduinoMegaSimulation();
            Write(m, "0x6C=FE 0x3B=07");
            m.PortJ.SetPinValue(7, true);
            m.RunCycles(4);
            Assert.That(m.Data[0x3B], Is.Zero, "PJ7");
        }
    }

    [Test(Description = "DI 0 or '-' on PH6:4, PH3, PH1, PJ7, PL7:3, PE3, PE1, PG5:0, PF7:0: toggling them clocks none of Timer/Counter1, 3, 4, 5 on its T pin")]
    public void PinsWithoutAnInputFunctionClockNoTimer()
    {
        var m = new ArduinoMegaSimulation();
        Write(m, "0x81=07 0x91=07 0xA1=07 0x121=07");
        var pins = new (char Port, byte Mask)[] { ('F', 0xFF), ('G', 0x3F), ('H', 0x7A), ('J', 0x80), ('L', 0xF8), ('E', 0x0A) };
        for (var round = 0; round < 6; round++)
            foreach (var (port, mask) in pins)
                for (byte i = 0; i < 8; i++)
                    if ((mask & 1 << i) != 0) { Port(m, port).SetPinValue(i, round % 2 == 0); m.RunCycles(4); }
        Assert.Multiple(() => {
            Assert.That(m.Cpu.ReadData(0x84), Is.Zero, "TCNT1");
            Assert.That(m.Cpu.ReadData(0x94), Is.Zero, "TCNT3");
            Assert.That(m.Cpu.ReadData(0xA4), Is.Zero, "TCNT4");
            Assert.That(m.Cpu.ReadData(0x124), Is.Zero, "TCNT5");
        });
    }

    [TestCase(0x00, 0x80, Description = "13.3.5 CLKO: \"The divided system clock will be output if the CKOUT Fuse is programmed, regardless of the PORTE7 and DDE7 settings\": DDE7 clear, PORTE7 set")]
    [TestCase(0x00, 0x00, Description = "13.3.5 CLKO: DDE7 and PORTE7 clear")]
    [TestCase(0x80, 0x80, Description = "13.3.5 CLKO: DDE7 and PORTE7 set")]
    public void ClkoIsAnOutputWhateverDde7AndPorte7(int ddr, int port)
    {
        var m = new ArduinoMegaSimulation();
        m.SelfProgramming.LowFuse = 0xBF;
        m.Reset();
        m.Cpu.Pc = 0;
        m.WithAsm($"LDI r16,0x{ddr:X2}\nOUT 0x0D,r16\nLDI r16,0x{port:X2}\nOUT 0x0E,r16\nNOP\nBREAK");
        m.RunToBreak();
        Assert.That(m.PortE.GetPinState(7), Is.Not.EqualTo(PinState.Input).And.Not.EqualTo(PinState.InputPullup).And.Not.EqualTo(PinState.High));
    }

    // Watchdog in system reset mode at 16 ms; the run ends inside the reset time-out that follows
    private static ArduinoMegaSimulation InTheResetTimeOut(byte lowFuse, byte highFuse)
    {
        var m = new ArduinoMegaSimulation();
        m.SelfProgramming.LowFuse = lowFuse;
        m.SelfProgramming.HighFuse = highFuse;
        m.Reset();
        m.Cpu.Pc = 0;
        m.WithAsm(@"
            ldi r16, 0x18
            ldi r17, 0x08
            sts 0x60, r16
            sts 0x60, r17
            loop: rjmp loop");
        m.RunCycles(400_000);
        Assert.That(m.Cpu.InReset, Is.True, "the run ends inside the reset time-out");
        return m;
    }

    [Test(Description = "13.3.5 CLKO: \"It will also be output during reset\": PE7 an output inside the reset time-out of a watchdog reset")]
    public void ClkoIsAnOutputDuringReset()
    {
        var m = InTheResetTimeOut(0xBF, 0xD8);
        Assert.That(m.PortE.GetPinState(7), Is.Not.EqualTo(PinState.Input).And.Not.EqualTo(PinState.InputPullup));
        Assert.That(m.PortE.GetPinState(6), Is.EqualTo(PinState.Input), "the other pins are tri-stated");
    }

    [Test(Description = "13.3.6: \"If the JTAG interface is enabled, the pull-up resistors on pins PF7(TDI), PF5(TMS), and PF4(TCK) will be activated even if a Reset occurs\": inside the reset time-out")]
    public void JtagPullUpsDuringReset()
    {
        var m = InTheResetTimeOut(0xFF, 0x98);
        Assert.Multiple(() => {
            Assert.That(m.PortF.GetPinState(7), Is.EqualTo(PinState.InputPullup), "PF7");
            Assert.That(m.PortF.GetPinState(5), Is.EqualTo(PinState.InputPullup), "PF5");
            Assert.That(m.PortF.GetPinState(4), Is.EqualTo(PinState.InputPullup), "PF4");
            Assert.That(m.PortF.GetPinState(6), Is.EqualTo(PinState.Input), "PF6 (PUOV 0)");
            Assert.That(m.PortF.GetPinState(3), Is.EqualTo(PinState.Input), "PF3");
        });
    }

    [Test(Description = "13.4.1 MCUCR: bits 6, 5, 3 and 2 are read-only and read 0, the initial value is 0: IN reads 0 at power-on and after OUT writes 0x6C twice")]
    public void McucrReservedBitsReadZero()
    {
        var m = new ArduinoMegaSimulation();
        m.Cpu.Pc = 0;
        m.WithAsm("IN r20,0x35\nLDI r16,0x6C\nOUT 0x35,r16\nOUT 0x35,r16\nIN r21,0x35\nBREAK");
        m.RunToBreak();
        Assert.That(m.Data[20], Is.Zero, "initial");
        Assert.That(m.Data[21], Is.Zero, "after the writes");
    }
}
