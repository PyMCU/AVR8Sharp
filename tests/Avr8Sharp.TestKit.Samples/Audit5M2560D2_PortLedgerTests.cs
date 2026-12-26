using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit3M2560C_PortOverrideTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), Ch 13 I/O-Ports on the Mega preset: the statements of 13.1 and 13.2 and the signals of the
/// override tables of ports A, B and D (Tables 13-1, 13-4, 13-7, 13-8) that the ledger's citations left unpinned.
/// </summary>
[TestFixture]
public class Audit5M2560D2_PortLedgerTests
{
    private const int Idle = 0x01, PowerDown = 0x05, Standby = 0x0D;

    private static readonly char[] AllPorts = { 'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'J', 'K', 'L' };

    [Test(Description = "13.1: \"The Port Input Pins I/O location is read only ... writing a logic one to a bit in the PINx Register, will result in a " +
                        "toggle in the corresponding bit in the Data Register\": OUT PINB stores nothing in PINB, which still reads the pin driven low from outside")]
    public void PinWriteStoresNothing()
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, false);
        m.WithAsm(@"
            ldi r16, 0x01
            out 0x03, r16
            nop
            nop
            in r20, 0x03
            in r21, 0x05
            break");
        m.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(m.Data[21], Is.EqualTo(0x01), "PORTB0 toggled");
            Assert.That(m.Data[20] & 1, Is.Zero, "PINB0 reads the pin, not the value written");
        });
    }

    [Test(Description = "13.1: \"the Pull-up Disable - PUD bit in MCUCR disables the pull-up function for all pins in all ports when set\": " +
                        "every pin of ports A to L, an input with PORTxn set, loses its pull-up when OUT writes PUD, and gets it back when PUD is cleared")]
    public void PudDisablesEveryPullUp()
    {
        var m = new ArduinoMegaSimulation();
        var addresses = new[] { 0x22, 0x25, 0x28, 0x2B, 0x2E, 0x31, 0x34, 0x102, 0x105, 0x108, 0x10B };
        m.WithAsm("ldi r16, 0xFF\n" + string.Concat(addresses.Select(a => $"sts 0x{a:X}, r16\n")) + "nop\nbreak\nldi r16, 0x10\nout 0x35, r16\nnop\nbreak\nclr r16\nout 0x35, r16\nnop\nbreak");
        void Expect(PinState state, string when)
        {
            foreach (var p in AllPorts)
                for (byte n = 0; n < (p == 'G' ? 6 : 8); n++)
                    Assert.That(Port(m, p).GetPinState(n), Is.EqualTo(state), $"P{p}{n} {when}");
        }
        m.RunToBreak();
        Assert.Multiple(() => Expect(PinState.InputPullup, "PUD clear"));
        m.Cpu.Pc++;
        m.RunToBreak();
        Assert.Multiple(() => Expect(PinState.Input, "PUD set"));
        m.Cpu.Pc++;
        m.RunToBreak();
        Assert.Multiple(() => Expect(PinState.InputPullup, "PUD cleared again"));
    }

    [TestCase(0, 0, 0, "Input", Description = "Table 13-1: DDxn 0, PORTxn 0, PUD X (0): input, no pull-up")]
    [TestCase(0, 0, 1, "Input", Description = "Table 13-1: DDxn 0, PORTxn 0, PUD X (1): input, no pull-up")]
    [TestCase(0, 1, 0, "InputPullup", Description = "Table 13-1: 0 1 0: input, pull-up")]
    [TestCase(0, 1, 1, "Input", Description = "Table 13-1: 0 1 1: input, no pull-up")]
    [TestCase(1, 0, 0, "Low", Description = "Table 13-1: 1 0 X (0): output low")]
    [TestCase(1, 0, 1, "Low", Description = "Table 13-1: 1 0 X (1): output low, PUD does not matter")]
    [TestCase(1, 1, 0, "High", Description = "Table 13-1: 1 1 X (0): output high")]
    [TestCase(1, 1, 1, "High", Description = "Table 13-1: 1 1 X (1): output high, PUD does not matter")]
    public void Table13_1(int ddr, int port, int pud, string state)
    {
        foreach (var pin in new[] { 0, 3, 7 })
            Check('F', pin, $"0x30={ddr << pin:X2} 0x31={port << pin:X2} 0x55={pud << 4:X2}", -1, state, -1);
    }

    // INTn masked with EICRA = eicra and a high level on its pin; PB0's pin change (PCIE0 set) wakes; returns EIFR bit n
    private static int MaskedHighIntFlagOnResuming(int n, int eicra, int smcr)
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, false);
        m.PortD.SetPinValue((byte)n, true);
        m.WithAsm($@"
            jmp main
            .org 0x24
            reti
            .org 0x200
        main:
            ldi r16, {eicra}
            sts 0x69, r16
            ldi r16, 0xFF
            out 0x1C, r16
            ldi r16, 0x01
            sts 0x6B, r16
            out 0x1B, r16
            sts 0x68, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1C
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True, "asleep");
        m.RunCycles(100);
        Assert.That(m.Cpu.IsSleeping, Is.True, "still asleep: INTn is masked");
        m.PortB.SetPinValue(0, true);
        m.RunToBreak();
        return (m.Data[20] >> n) & 1;
    }

    [TestCase(0, 0x03, PowerDown, Description = "13.2.5: \"If a logic high level ('one') is present on an asynchronous external interrupt pin configured as 'Interrupt on Rising Edge, Falling Edge, or Any Logic Change on Pin' while the external interrupt is not enabled, the corresponding External Interrupt Flag will be set when resuming\": INT0 rising edge, power-down")]
    [TestCase(0, 0x02, PowerDown, Description = "13.2.5, the same sentence: INT0 falling edge, power-down")]
    [TestCase(3, 0xC0, Standby, Description = "13.2.5, the same sentence: INT3 rising edge, standby")]
    [TestCase(2, 0x20, Standby, Description = "13.2.5, the same sentence: INT2 falling edge, standby")]
    public void HighOnMaskedEdgePinSetsFlagOnResuming(int n, int eicra, int smcr)
    {
        Assert.That(MaskedHighIntFlagOnResuming(n, eicra, smcr), Is.EqualTo(1));
    }

    [Test(Description = "Table 13-4 PA6: PUOE = DDOE = PVOE = SRE: with SRE cleared again PA6 is a port pin, DDA6 and PORTA6 drive it")]
    public void PortA_SreClearedGivesThePinBack()
    {
        Check('A', 6, "0x21=FF 0x22=40 0x74=80 0x74=00", -1, "High", -1);
        Check('A', 1, "0x21=FF 0x22=00 0x74=80 0x74=00", -1, "Low", -1);
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
    [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)]
    [Description("Tables 13-7 and 13-8: DI = PCINTn INPUT on PBn, 13.3.2 \"PCINTn, Pin Change Interrupt source n: The PBn pin can serve as an " +
                 "external interrupt source\": a rise on PBn sets PCIF0 with PCMSK0 bit n set, and not with every other bit set")]
    public void PinChangeInputOnEveryPortBPin(int pin)
    {
        foreach (var own in new[] { true, false }) {
            var m = new ArduinoMegaSimulation();
            m.PortB.SetPinValue((byte)pin, false);
            var mask = own ? 1 << pin : 0xFF & ~(1 << pin);
            Write(m, $"0x6B={mask:X2} 0x3B=07");
            m.PortB.SetPinValue((byte)pin, true);
            m.RunCycles(4);
            Assert.That(m.Data[0x3B], Is.EqualTo(own ? 1 : 0), $"PB{pin}, PCMSK0 = 0x{mask:X2}");
        }
    }

    // PBn with PCMSK0 bit n; PCIE0 set or clear; asleep in smcr. Wake by INT0 low level (PCIE0 clear) or the pin change itself.
    // Returns PCIFR bit 0 after the sleep (PCIE0 clear) or 1 if the PCINT0 vector ran (PCIE0 set).
    private static int PinChangeInSleep(int pin, bool pcie, int smcr)
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue((byte)pin, false);
        m.PortD.SetPinValue(0, true);
        m.WithAsm($@"
            jmp main
            .org 0x04
            clr r17
            out 0x1D, r17
            reti
            .org 0x24
            ldi r21, 1
            reti
            .org 0x200
        main:
            clr r21
            ldi r16, {1 << pin}
            sts 0x6B, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, {(pcie ? 1 : 0)}
            sts 0x68, r16
            ldi r16, {(pcie ? 0 : 1)}
            out 0x1D, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1B
            break
        ");
        m.RunCycles(200);
        Assert.That(m.Cpu.IsSleeping, Is.True, "asleep");
        m.PortB.SetPinValue((byte)pin, true);
        m.RunCycles(10);
        if (pcie) {
            m.RunToBreak();
            return m.Data[21];
        }
        m.PortB.SetPinValue((byte)pin, false);
        m.RunCycles(10);
        Assert.That(m.Cpu.IsSleeping, Is.True, "still asleep: PCIE0 is clear");
        m.PortD.SetPinValue(0, false);
        m.RunToBreak();
        return m.Data[20] & 1;
    }

    [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)]
    [Description("Table 13-7 PB7:4: DIEOE = PCINTn • PCIE0, DIEOV = 1; 13.2.5 SLEEP clamps the input in power-down otherwise: with PCIE0 clear " +
                 "a pulse sets no PCIF0 in power-down (and does in idle), with PCIE0 set the rise wakes the CPU into the PCINT0 vector")]
    public void PortB7To4_DigitalInputEnableInSleep(int pin)
    {
        Assert.Multiple(() =>
        {
            Assert.That(PinChangeInSleep(pin, false, PowerDown), Is.Zero, "PCINTn alone, power-down: clamped");
            Assert.That(PinChangeInSleep(pin, false, Idle), Is.EqualTo(1), "idle: no clamp");
            Assert.That(PinChangeInSleep(pin, true, PowerDown), Is.EqualTo(1), "PCINTn • PCIE0, power-down: the input stays enabled");
        });
    }

    [Test(Description = "Table 13-8 PB3: PUOE = DDOE = SPE • MSTR: the master stays a master (SS driven high, MSTR reads back) and MISO is an " +
                        "input whatever DDB3, with the pull-up of PORTB3 and none with PUD")]
    public void PortB3_MasterWithSsHigh()
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, true);
        Check('B', 3, "0x24=08 0x25=08 0x4C=50", -1, "InputPullup", -1, m);
        Assert.That(m.Cpu.ReadData(0x4C), Is.EqualTo(0x50), "SPCR: SPE and MSTR");
        Check('B', 3, "0x55=10", -1, "Input", -1, m);
        Check('B', 3, "0x55=00 0x24=00 0x25=00", 1, "Input", 1, m);
    }
}
