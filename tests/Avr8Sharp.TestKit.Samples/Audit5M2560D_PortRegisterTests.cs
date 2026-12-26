using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), Ch 13 I/O-Ports on the Mega preset with firmware: the read-modify-write of SBI and CBI (13.1),
/// the code example of 13.2.4, the reset of every port (Figure 13-2, 13.2.1, 13.2.6), and the slave MISO pin while SS
/// is high (13.3.2 and Table 13-8 against 21.1.1).
/// </summary>
[TestFixture]
public class Audit5M2560D_PortRegisterTests
{
    [Test(Description = "13.1: \"the direction of one port pin can be changed without unintentionally changing the direction of any other pin with " +
                        "the SBI and CBI instructions. The same applies when changing drive value ... or enabling/disabling of pull-up resistors\"")]
    public void SbiAndCbiChangeOnePinOnly()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x5A
            out 0x04, r16       ; DDRB
            ldi r16, 0xA5
            out 0x05, r16       ; PORTB
            sbi 0x04, 0
            cbi 0x04, 1
            sbi 0x05, 1
            cbi 0x05, 0
            in r20, 0x04
            in r21, 0x05
            break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x59), "DDRB: bit 0 set, bit 1 cleared, the rest as written");
            Assert.That(mega.Data[21], Is.EqualTo(0xA6), "PORTB: bit 1 set, bit 0 cleared, the rest as written");
            Assert.That(mega.PortB.GetPinState(1), Is.EqualTo(PinState.InputPullup), "PB1 an input with its pull-up");
            Assert.That(mega.PortB.GetPinState(0), Is.EqualTo(PinState.Low), "PB0 an output low");
            Assert.That(mega.PortB.GetPinState(7), Is.EqualTo(PinState.InputPullup), "PB7 untouched");
            Assert.That(mega.PortB.GetPinState(6), Is.EqualTo(PinState.Low), "PB6 untouched");
        });
    }

    [Test(Description = "13.2.2: \"Note that the SBI instruction can be used to toggle one single bit in a port\": SBI PINB,0 with PB7:4 high " +
                        "toggles PORTB0 alone")]
    public void SbiOnPinxTogglesOneBit()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0xFF
            out 0x04, r16
            ldi r16, 0xF0
            out 0x05, r16
            nop
            sbi 0x03, 0
            in r20, 0x05
            sbi 0x03, 0
            in r21, 0x05
            break");
        mega.RunToBreak();
        Assert.That(new[] { mega.Data[20], mega.Data[21] }, Is.EqualTo(new byte[] { 0xF1, 0xF0 }));
    }

    [Test(Description = "13.2.4 Assembly Code Example: pull-ups on PB7 and PB6, PB1 and PB0 high, PB3 and PB2 low, then a nop and IN PINB " +
                        "reads back the values just assigned (PB5 driven high and PB4 low from outside)")]
    public void CodeExampleReadsBackTheAssignedValues()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(5, true);
        mega.PortB.SetPinValue(4, false);
        mega.WithAsm(@"
            ldi r16, 0xC3
            ldi r17, 0x0F
            out 0x05, r16
            out 0x04, r17
            nop
            in r16, 0x03
            break");
        mega.RunToBreak();
        Assert.That(mega.Data[16], Is.EqualTo(0xE3));
    }

    private static readonly int[] PinAddresses = { 0x20, 0x23, 0x26, 0x29, 0x2C, 0x2F, 0x32, 0x100, 0x103, 0x106, 0x109 };

    [TestCase(0xFF, Description = "Figure 13-2: DDxn and PORTxn are cleared by RESET; 13.2.1: \"The port pins are tri-stated when reset condition " +
                                  "becomes active\": every pin of ports A to L, outputs high before the reset, is an input without pull-up after it")]
    [TestCase(0x00, Description = "13.2.6: \"In this case, the pull-up will be disabled during reset\": every pin of ports A to L, inputs with " +
                                  "their pull-ups before the reset, has none after it")]
    public void ResetTriStatesEveryPort(int ddr)
    {
        var mega = new ArduinoMegaSimulation();
        var writes = string.Concat(PinAddresses.Select(a => $"ldi r16, 0x{ddr:X2}\nsts 0x{a + 1:X}, r16\nldi r16, 0xFF\nsts 0x{a + 2:X}, r16\n"));
        mega.WithAsm(writes + "break");
        mega.RunToBreak();
        var ports = new[] { mega.PortA, mega.PortB, mega.PortC, mega.PortD, mega.PortE, mega.PortF, mega.PortG, mega.PortH, mega.PortJ, mega.PortK, mega.PortL };
        Assert.That(mega.PortL.GetPinState(0), Is.EqualTo(ddr == 0xFF ? PinState.High : PinState.InputPullup), "before the reset");
        mega.Reset();
        Assert.Multiple(() =>
        {
            for (var p = 0; p < ports.Length; p++) {
                var pins = PinAddresses[p] == 0x32 ? 6 : 8;
                for (byte n = 0; n < pins; n++)
                    Assert.That(ports[p].GetPinState(n), Is.EqualTo(PinState.Input), $"port {p} pin {n}");
                Assert.That(mega.Cpu.ReadData((ushort)(PinAddresses[p] + 1)), Is.Zero, $"DDR at 0x{PinAddresses[p] + 1:X}");
                Assert.That(mega.Cpu.ReadData((ushort)(PinAddresses[p] + 2)), Is.Zero, $"PORT at 0x{PinAddresses[p] + 2:X}");
            }
        });
    }

    [Test(Description = "21.1.1: \"When SS is held low, the SPI is activated, and MISO becomes an output if configured so by the user ... When SS " +
                        "is driven high, all pins are inputs\", against 13.3.2 and Table 13-8, which give slave MISO to DDB3 alone (the reading " +
                        "docs/compat/index.md takes): DDB3 set, PB3 driven while SS is low, released while it is high")]
    public void SlaveMisoReleasedWhileSsIsHigh()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortB.SetPinValue(0, false);
        mega.WithAsm(@"
            ldi r16, 0x08
            out 0x04, r16       ; DDB3
            ldi r16, 0x40
            out 0x2C, r16       ; SPCR: SPE, slave
            ldi r16, 0xFF
            out 0x2E, r16       ; SPDR: MSB 1 on MISO
            nop
            break");
        mega.RunToBreak();
        Assert.That(mega.PortB.GetPinState(3), Is.EqualTo(PinState.High), "SS low: MISO driven with SPDR's MSB");
        mega.PortB.SetPinValue(0, true);
        mega.RunCycles(2);
        Assert.That(mega.PortB.GetPinState(3), Is.EqualTo(PinState.Input), "SS high: MISO an input");
    }
}
