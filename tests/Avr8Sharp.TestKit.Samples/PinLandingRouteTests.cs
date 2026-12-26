using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// A pin moved by a register write other than PORTx, DDRx or PINx lands as one written by PORTx: a write in cycle C is in
/// effect from the start of C + 1, a listener dates the edge C + 1 (Cpu.EventCycle), PINx reads it from C + 2 ("The out
/// instruction sets the SYNC LATCH signal at the positive edge of the clock. In this case, the delay tpd through the
/// synchronizer is 1 system clock period", Figure 14-4), and the pin change flag rises two clocks after that ("Timing of
/// pin change interrupts", Figure 13-1), on C + 4. Each route by OUT where OUT reaches the register, and by STS (whose
/// write is in its second cycle) placed to write in the same cycle C.
/// </summary>
[TestFixture]
public class PinLandingRouteTests
{
    public sealed record Route(
        string Name, Func<AvrTestSimulation> Board, Func<AvrTestSimulation, GpioPort> Port, Action<AvrTestSimulation> Setup,
        ushort Register, byte Value, byte PinIo, byte Pin, byte Before, ushort FlagIo = 0, byte FlagBit = 0)
    {
        public override string ToString() => Name;
    }

    private static readonly Func<AvrTestSimulation> Uno = () => new ArduinoUnoSimulation();
    private static readonly Func<AvrTestSimulation> Mega = () => new ArduinoMegaSimulation();
    private static readonly Func<AvrTestSimulation> Tiny85 = () => new ATtiny85Simulation();

    public static IEnumerable<Route> Routes()
    {
        // MCUCR's PUD: PD4 pulled up, then not; PCINT20 watches it
        yield return new("PUD (MCUCR)", Uno, s => ((ArduinoUnoSimulation)s).PortD, s =>
        {
            s.Cpu.WriteData(0x2B, 0x10);
            s.Cpu.WriteData(0x6D, 0x10);
        }, 0x55, 0x10, 0x09, 4, 1, 0x1B, 0x04);
        // DIDR0: PC0 driven high, its input disabled; PCINT8 in PCMSK1 with PCIE1 clear sets the flag alone
        yield return new("DIDR0", Uno, s => ((ArduinoUnoSimulation)s).PortC, s =>
        {
            ((ArduinoUnoSimulation)s).PortC.SetPinValue(0, true);
            s.Cpu.WriteData(0x6C, 0x01);
        }, 0x7E, 0x01, 0x06, 0, 1, 0x1B, 0x02);
        // PCICR: the enabled pin change interrupt keeps PC0's input against DIDR0
        yield return new("PCICR (DIDR0 set)", Uno, s => ((ArduinoUnoSimulation)s).PortC, s =>
        {
            ((ArduinoUnoSimulation)s).PortC.SetPinValue(0, true);
            s.Cpu.WriteData(0x7E, 0x01);
            s.Cpu.WriteData(0x6C, 0x01);
        }, 0x68, 0x02, 0x06, 0, 0, 0x1B, 0x02);
        // ATtiny85 GIMSK: INT0 keeps PB2's input against ADC1D
        yield return new("GIMSK INT0 (ADC1D set)", Tiny85, s => ((ATtiny85Simulation)s).PortB, s =>
        {
            ((ATtiny85Simulation)s).PortB.SetPinValue(2, true);
            s.Cpu.WriteData(0x34, 0x04);
            s.Cpu.WriteData(0x35, 0x04);
        }, 0x5B, 0x40, 0x16, 2, 0, 0x3A, 0x20);
        // ATtiny85 USICR: USISIE keeps PB2's input against ADC1D
        yield return new("USICR USISIE (ADC1D set)", Tiny85, s => ((ATtiny85Simulation)s).PortB, s =>
        {
            ((ATtiny85Simulation)s).PortB.SetPinValue(2, true);
            s.Cpu.WriteData(0x34, 0x04);
            s.Cpu.WriteData(0x35, 0x04);
        }, 0x2D, 0x80, 0x16, 2, 0, 0x3A, 0x20);
        // ATtiny85 USICR USIWM0 (three-wire mode): DO (PB1) takes USIDR's MSB, 1, from PORTB1, 0
        yield return new("USICR three-wire DO", Tiny85, s => ((ATtiny85Simulation)s).PortB, s =>
        {
            s.Cpu.WriteData(0x2F, 0x80);
            s.Cpu.WriteData(0x37, 0x02);
            s.Cpu.WriteData(0x35, 0x02);
        }, 0x2D, 0x10, 0x16, 1, 0, 0x3A, 0x20);
        // UCSR0B TXEN: TXD (PD1) taken by the transmitter, idle high
        yield return new("UCSR0B TXEN", Uno, s => ((ArduinoUnoSimulation)s).PortD, s => s.Cpu.WriteData(0x6D, 0x02),
            0xC1, 0x08, 0x09, 1, 0, 0x1B, 0x04);
        // SPCR master: MISO (PB4) forced to an input, which the host holds high while PORTB4 drives it low
        yield return new("SPCR master", Uno, s => ((ArduinoUnoSimulation)s).PortB, s =>
        {
            ((ArduinoUnoSimulation)s).PortB.SetPinValue(4, true);
            s.Cpu.WriteData(0x24, 0x14);
            s.Cpu.WriteData(0x25, 0x04);
            s.Cpu.WriteData(0x6B, 0x10);
        }, 0x4C, 0x50, 0x03, 4, 0, 0x1B, 0x01);
        // TWCR TWEN: SDA (PC4) driven low by PORTC4, then an input (DDOE TWEN, DDOV SDA_OUT released) that reads the
        // level the host holds on the bus
        yield return new("TWCR TWEN", Uno, s => ((ArduinoUnoSimulation)s).PortC, s =>
        {
            ((ArduinoUnoSimulation)s).PortC.SetPinValue(4, true);
            s.Cpu.WriteData(0x27, 0x10);
            s.Cpu.WriteData(0x6C, 0x10);
        }, 0xBC, 0x04, 0x06, 4, 0, 0x1B, 0x02);
        // TCCR0A COM0A1:0 = 11: OC0A (0) takes PD6 from PORTD6 (1)
        yield return new("TCCR0A COM0A", Uno, s => ((ArduinoUnoSimulation)s).PortD, s =>
        {
            s.Cpu.WriteData(0x2A, 0x40);
            s.Cpu.WriteData(0x2B, 0x40);
            s.Cpu.WriteData(0x6D, 0x40);
        }, 0x44, 0xC0, 0x09, 6, 1, 0x1B, 0x04);
        // XMCRA SRE: WR (PG0) driven high by the external memory interface
        yield return new("XMCRA SRE", Mega, s => ((ArduinoMegaSimulation)s).PortG, _ => { }, 0x74, 0x80, 0x12, 0, 0);
        // ASSR AS2: PG4 loses its pull-up and its input
        yield return new("ASSR AS2", Mega, s => ((ArduinoMegaSimulation)s).PortG, s => s.Cpu.WriteData(0x34, 0x10),
            0xB6, 0x20, 0x12, 4, 1);
    }

    private static string Write(Route r, bool byOut) =>
        byOut ? $"out 0x{r.Register - 0x20:X2}, r16" : $"sts 0x{r.Register:X4}, r16";

    private static bool OutReaches(Route r) => r.Register is >= 0x20 and < 0x60;

    // Runs ldi, the write, and the readers after it; returns the write's cycle C, the edge's date and the registers read
    private static (ulong C, ulong Edge, byte[] Regs) Run(Route r, bool byOut, string readers)
    {
        var sim = r.Board();
        r.Setup(sim);
        sim.RunCycles(10);
        if (r.FlagIo != 0) sim.Cpu.WriteData((ushort)(r.FlagIo + 0x20), r.FlagBit);
        ulong edge = 0;
        // The level the pin reads as an input, each time it changes
        r.Port(sim).AddPinInputListener(r.Pin, _ =>
        {
            if (edge == 0) edge = sim.Cpu.EventCycle;
        });
        sim.WithAsm($"ldi r16, 0x{r.Value:X2}\n{Write(r, byOut)}\n{readers}\nbreak");
        sim.Cpu.Pc = 0;
        sim.RunToAddress(2);
        var c = sim.Cpu.Cycles + (byOut ? 0UL : 1UL);
        sim.RunToBreak();
        return (c, edge, [sim.Data[17], sim.Data[18], sim.Data[19], sim.Data[20]]);
    }

    [TestCaseSource(nameof(Routes))]
    public void PinReadsFromTheCycleAfterTheLanding(Route r)
    {
        foreach (var byOut in OutReaches(r) ? new[] { true, false } : new[] { false })
        {
            var how = byOut ? "OUT" : "STS";
            var pin = $"0x{r.PinIo:X2}";
            var lds = $"0x{r.PinIo + 0x20:X4}";
            // IN in C + 1 and C + 2; LDS reading in C + 2 and, after a NOP, in C + 3
            var ins = Run(r, byOut, $"in r17, {pin}\nin r18, {pin}");
            var loads = Run(r, byOut, $"lds r19, {lds}\nnop\nnop\nlds r20, {lds}");
            var after = r.Before ^ 1;
            Assert.Multiple(() =>
            {
                Assert.That((ins.Regs[0] >> r.Pin) & 1, Is.EqualTo(r.Before), $"{how}: IN in C + 1");
                Assert.That((ins.Regs[1] >> r.Pin) & 1, Is.EqualTo(after), $"{how}: IN in C + 2");
                Assert.That((loads.Regs[2] >> r.Pin) & 1, Is.EqualTo(after), $"{how}: LDS reading in C + 2");
                Assert.That((loads.Regs[3] >> r.Pin) & 1, Is.EqualTo(after), $"{how}: LDS reading later");
                Assert.That(ins.Edge, Is.EqualTo(ins.C + 1), $"{how}: the listener's date");
            });
        }
    }

    // The routes whose pin has a pin change interrupt behind it
    public static IEnumerable<Route> RoutesWithAPinChangeFlag() => Routes().Where(r => r.FlagIo != 0);

    [TestCaseSource(nameof(RoutesWithAPinChangeFlag))]
    public void PinChangeFlagRisesTwoClocksAfterPinSync(Route r)
    {
        foreach (var byOut in OutReaches(r) ? new[] { true, false } : new[] { false })
        {
            var how = byOut ? "OUT" : "STS";
            var flag = $"0x{r.FlagIo:X2}";
            // IN in C + 1, C + 2, C + 3 and C + 4
            var run = Run(r, byOut, $"in r17, {flag}\nin r18, {flag}\nin r19, {flag}\nin r20, {flag}");
            Assert.Multiple(() =>
            {
                Assert.That(run.Regs[2] & r.FlagBit, Is.Zero, $"{how}: the flag in C + 3");
                Assert.That(run.Regs[3] & r.FlagBit, Is.EqualTo(r.FlagBit), $"{how}: the flag in C + 4");
            });
        }
    }

    // INT0 in any-change mode on PD2, an output moved by OUT PORTD in cycle C: the edge lands on C + 1 and its flag is
    // there at once (the datasheets give INTn no delay), so IN reads INTF0 set in C + 1
    [Test(Description = "INTF0 for an edge an OUT makes on PD2 in cycle C reads set from C + 1")]
    public void Int0FlagAtTheLanding()
    {
        var uno = new ArduinoUnoSimulation();
        uno.Cpu.WriteData(0x2A, 0x04);   // DDRD2
        uno.Cpu.WriteData(0x69, 0x01);   // EICRA: any change on INT0
        uno.RunCycles(4);
        uno.Cpu.WriteData(0x3C, 0x01);
        uno.WithAsm("ldi r16, 0x04\nout 0x0B, r16\nin r17, 0x1C\nbreak");
        uno.Cpu.Pc = 0;
        uno.RunToBreak();
        Assert.That(uno.Data[17] & 1, Is.EqualTo(1));
    }
}
