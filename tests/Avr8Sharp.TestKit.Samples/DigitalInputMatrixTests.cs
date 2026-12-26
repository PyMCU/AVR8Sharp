using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Every combination of the terms of a pin's digital input enable, awake and in each sleep mode of each preset, against a
/// reference written from the override rows of the port tables, not from the emulator: DIEOE is the OR of the row's terms
/// with its DIDR bit, DIEOV the OR of the terms without it ("PCINTn • PCIEx", "INTn ENABLE", "USISIE"; the ATtiny25/45/85's
/// and ATtiny13A's rows read in that form, with INT0 a term as the ATtiny24/44/84's PB2 prints it). When DIEOE is clear the
/// input is on, except while SLEEP clamps it ("set by the MCU Sleep Controller in Power-down mode, Power-save mode, and
/// Standby mode", with extended standby on the megas). The pin change logic takes that input ("PCINTn INPUT"), so a pulse
/// sets PCIF only through an enabled input, and a clamp that falls on a high pin and rises under it is a change.
/// The CPU sleeps with I clear, so nothing wakes or serves it; the host ends the sleep by moving the program counter.
/// </summary>
[TestFixture]
public class DigitalInputMatrixTests
{
    // Where the terms of one pin live; 0 for a term the pin's row does not have
    private sealed record Pin(
        string Name, Func<AvrTestSimulation> Board, Func<AvrTestSimulation, GpioPort> Port, byte Index, ushort PinRegister,
        ushort Pcmsk, byte PcmskBit, ushort Pcicr, byte PcieBit, ushort Pcifr, byte PcifBit,
        ushort Eimsk, byte EimskBit, ushort Usicr, ushort Didr, byte DidrBit)
    {
        /// <summary>Fuses or registers that give the pin to the chip, set on the fresh board.</summary>
        public Action<AvrTestSimulation>? Fuses { get; init; }
        /// <summary>The pin's row turns its digital input off whatever the other terms say (DIEOE 1, DIEOV 0).</summary>
        public bool InputOff { get; init; }
        /// <summary>
        /// An external clock input whose row keeps the input on in every mode but power-down and off in power-down,
        /// whatever the other terms say (ATtiny24/44/84 Table 10-9, PB0: DIEOV "EXT_CLOCK • PWR_DOWN", PWR_DOWN barred).
        /// </summary>
        public bool ClockInput { get; init; }
    }

    private sealed record Mode(string Name, ushort Register, byte Value, bool Clamps);

    private static readonly Mode[] MegaModes =
    [
        new("idle", 0x53, 0x01, false), new("ADC noise reduction", 0x53, 0x03, false), new("power-down", 0x53, 0x05, true),
        new("power-save", 0x53, 0x07, true), new("standby", 0x53, 0x0D, true), new("extended standby", 0x53, 0x0F, true),
    ];

    private static readonly Mode[] Tiny85Modes =
        [new("idle", 0x55, 0x20, false), new("ADC noise reduction", 0x55, 0x28, false), new("power-down", 0x55, 0x30, true)];

    private static readonly Mode[] Tiny84Modes = [.. Tiny85Modes, new("standby", 0x55, 0x38, true)];

    // The terms a combination sets, by bit: 0 the pin's PCMSK bit, 1 its group's PCIE, 2 its INTn enable, 3 USISIE, 4 DIDR
    private static IEnumerable<int> Combinations(Pin pin)
    {
        var present = (pin.Pcmsk != 0 ? 0b00011 : 0) | (pin.Eimsk != 0 ? 0b00100 : 0) | (pin.Usicr != 0 ? 0b01000 : 0) |
                      (pin.Didr != 0 ? 0b10000 : 0);
        for (var c = 0; c < 32; c++)
            if ((c & ~present) == 0) yield return c;
    }

    // The reference: whether the row's terms keep the input (DIEOV), and whether DIDR asks to disable it
    private static bool Kept(int c) => (c & 0b00011) == 0b00011 || (c & 0b00100) != 0 || (c & 0b01000) != 0;
    private static bool Disabled(int c) => (c & 0b10000) != 0;
    private static bool OnAwake(Pin pin, int c) => pin.ClockInput || !pin.InputOff && (!Disabled(c) || Kept(c));
    private static bool OnAsleep(Pin pin, int c, Mode mode) =>
        pin.ClockInput ? mode.Name != "power-down" : !pin.InputOff && (mode.Clamps ? Kept(c) : OnAwake(pin, c));

    // Flash: word 0 SLEEP, word 1 RJMP to itself
    private static readonly ushort[] Program = [0x9588, 0xCFFF];

    private static AvrTestSimulation Set(Pin pin, int c, bool level)
    {
        var sim = pin.Board();
        pin.Fuses?.Invoke(sim);
        sim.Cpu.LoadProgram(Program);
        sim.Cpu.Pc = 1;
        pin.Port(sim).SetPinValue(pin.Index, level);
        sim.RunCycles(4);
        var cpu = sim.Cpu;
        if ((c & 1) != 0) cpu.WriteData(pin.Pcmsk, (byte)(cpu.ReadData(pin.Pcmsk) | pin.PcmskBit));
        if ((c & 2) != 0) cpu.WriteData(pin.Pcicr, (byte)(cpu.ReadData(pin.Pcicr) | pin.PcieBit));
        if ((c & 4) != 0) cpu.WriteData(pin.Eimsk, (byte)(cpu.ReadData(pin.Eimsk) | pin.EimskBit));
        if ((c & 8) != 0) cpu.WriteData(pin.Usicr, 0x80);
        if ((c & 16) != 0) cpu.WriteData(pin.Didr, (byte)(cpu.ReadData(pin.Didr) | pin.DidrBit));
        sim.RunCycles(4);
        if (pin.Pcifr != 0) cpu.WriteData(pin.Pcifr, pin.PcifBit);
        return sim;
    }

    private static void Sleep(AvrTestSimulation sim, Mode mode)
    {
        sim.Cpu.WriteData(mode.Register, mode.Value);
        sim.Cpu.Pc = 0;
        sim.RunCycles(10);
    }

    private static string Describe(int c) =>
        $"PCMSK {c & 1} PCIE {(c >> 1) & 1} INT {(c >> 2) & 1} USISIE {(c >> 3) & 1} DIDR {(c >> 4) & 1}";

    private static List<string> Walk(Pin pin, Mode[] modes)
    {
        var failures = new List<string>();
        foreach (var c in Combinations(pin))
        {
            // Awake: PINx reads a high pin through the enabled input only
            var awake = Set(pin, c, true);
            var reads = (awake.Data[pin.PinRegister] & (1 << pin.Index)) != 0;
            if (reads != OnAwake(pin, c)) failures.Add($"{pin.Name} awake, {Describe(c)}: PINx {(reads ? 1 : 0)}");
            if (pin.Pcmsk == 0) continue;

            foreach (var mode in modes)
            {
                // A pulse during the sleep reaches the pin change logic through the input as the sleep leaves it
                var pulse = Set(pin, c, false);
                Sleep(pulse, mode);
                if (!pulse.Cpu.IsSleeping) { failures.Add($"{pin.Name} {mode.Name}: not asleep"); continue; }
                pin.Port(pulse).SetPinValue(pin.Index, true);
                pulse.RunCycles(10);
                pin.Port(pulse).SetPinValue(pin.Index, false);
                pulse.RunCycles(10);
                var flag = (pulse.Data[pin.Pcifr] & pin.PcifBit) != 0;
                var expected = (c & 1) != 0 && OnAsleep(pin, c, mode);
                if (flag != expected) failures.Add($"{pin.Name} {mode.Name}, pulse, {Describe(c)}: PCIF {(flag ? 1 : 0)}");

                // A pin high throughout: the clamp, where there is one, falls on it and rises under it again
                var high = Set(pin, c, true);
                Sleep(high, mode);
                high.Cpu.Pc = 1;
                high.RunCycles(10);
                var released = (high.Data[pin.Pcifr] & pin.PcifBit) != 0;
                var change = (c & 1) != 0 && OnAwake(pin, c) && !OnAsleep(pin, c, mode);
                if (released != change) failures.Add($"{pin.Name} {mode.Name}, held high, {Describe(c)}: PCIF {(released ? 1 : 0)}");
            }
        }
        return failures;
    }

    [Test(Description = "ATmega328P: PD2 (INT0, PCINT18), PB0 (PCINT0), PC0 (ADC0, PCINT8, DIDR0)")]
    public void Uno()
    {
        Func<AvrTestSimulation> uno = () => new ArduinoUnoSimulation();
        Pin[] pins =
        [
            new("PD2", uno, s => ((ArduinoUnoSimulation)s).PortD, 2, 0x29, 0x6D, 0x04, 0x68, 0x04, 0x3B, 0x04, 0x3D, 0x01, 0, 0, 0),
            new("PB0", uno, s => ((ArduinoUnoSimulation)s).PortB, 0, 0x23, 0x6B, 0x01, 0x68, 0x01, 0x3B, 0x01, 0, 0, 0, 0, 0),
            new("PC0", uno, s => ((ArduinoUnoSimulation)s).PortC, 0, 0x26, 0x6C, 0x01, 0x68, 0x02, 0x3B, 0x02, 0, 0, 0, 0x7E, 0x01),
        ];
        var failures = pins.SelectMany(p => Walk(p, MegaModes)).ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "ATmega2560: PB0, PE0 (PCINT8), PK0 (ADC8, PCINT16, DIDR2), PD0 (INT0), PE4 (INT4), PF0 (ADC0, DIDR0), PA0 (none)")]
    public void Mega()
    {
        Func<AvrTestSimulation> mega = () => new ArduinoMegaSimulation();
        Pin[] pins =
        [
            new("PB0", mega, s => ((ArduinoMegaSimulation)s).PortB, 0, 0x23, 0x6B, 0x01, 0x68, 0x01, 0x3B, 0x01, 0, 0, 0, 0, 0),
            new("PE0", mega, s => ((ArduinoMegaSimulation)s).PortE, 0, 0x2C, 0x6C, 0x01, 0x68, 0x02, 0x3B, 0x02, 0, 0, 0, 0, 0),
            new("PK0", mega, s => ((ArduinoMegaSimulation)s).PortK, 0, 0x106, 0x6D, 0x01, 0x68, 0x04, 0x3B, 0x04, 0, 0, 0, 0x7D, 0x01),
            new("PD0", mega, s => ((ArduinoMegaSimulation)s).PortD, 0, 0x29, 0, 0, 0, 0, 0, 0, 0x3D, 0x01, 0, 0, 0),
            new("PE4", mega, s => ((ArduinoMegaSimulation)s).PortE, 4, 0x2C, 0, 0, 0, 0, 0, 0, 0x3D, 0x10, 0, 0, 0),
            new("PF0", mega, s => ((ArduinoMegaSimulation)s).PortF, 0, 0x2F, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x7E, 0x01),
            new("PA0", mega, s => ((ArduinoMegaSimulation)s).PortA, 0, 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
        ];
        var failures = pins.SelectMany(p => Walk(p, MegaModes)).ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "ATtiny85: PB2 (INT0, PCINT2, ADC1D, USI), PB0 (PCINT0, AIN0D, USI), PB1 (PCINT1, AIN1D), PB3 (PCINT3, ADC3D)")]
    public void Attiny85()
    {
        Func<AvrTestSimulation> tiny = () => new ATtiny85Simulation();
        Func<AvrTestSimulation, GpioPort> b = s => ((ATtiny85Simulation)s).PortB;
        Pin[] pins =
        [
            new("PB2", tiny, b, 2, 0x36, 0x35, 0x04, 0x5B, 0x20, 0x5A, 0x20, 0x5B, 0x40, 0x2D, 0x34, 0x04),
            new("PB0", tiny, b, 0, 0x36, 0x35, 0x01, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0x2D, 0x34, 0x01),
            new("PB1", tiny, b, 1, 0x36, 0x35, 0x02, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x02),
            new("PB3", tiny, b, 3, 0x36, 0x35, 0x08, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x08),
        ];
        var failures = pins.SelectMany(p => Walk(p, Tiny85Modes)).ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "ATtiny84: PB2 (INT0, PCINT10), PA4 (PCINT4, ADC4D, USI), PA0 (PCINT0, ADC0D), PB0 (PCINT8)")]
    public void Attiny84()
    {
        Func<AvrTestSimulation> tiny = () => ATtinyX4Simulation.ATtiny84();
        Func<AvrTestSimulation, GpioPort> a = s => ((ATtinyX4Simulation)s).PortA;
        Func<AvrTestSimulation, GpioPort> b = s => ((ATtinyX4Simulation)s).PortB;
        Pin[] pins =
        [
            new("PB2", tiny, b, 2, 0x36, 0x40, 0x04, 0x5B, 0x20, 0x5A, 0x20, 0x5B, 0x40, 0, 0, 0),
            new("PA4", tiny, a, 4, 0x39, 0x32, 0x10, 0x5B, 0x10, 0x5A, 0x10, 0, 0, 0x2D, 0x21, 0x10),
            new("PA0", tiny, a, 0, 0x39, 0x32, 0x01, 0x5B, 0x10, 0x5A, 0x10, 0, 0, 0, 0x21, 0x01),
            new("PB0", tiny, b, 0, 0x36, 0x40, 0x01, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0, 0),
        ];
        var failures = pins.SelectMany(p => Walk(p, Tiny84Modes)).ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "ATtiny13A: PB1 (INT0, PCINT1, AIN1D), PB0 (PCINT0, AIN0D), PB2 (PCINT2, ADC1D)")]
    public void Attiny13()
    {
        Func<AvrTestSimulation> tiny = () => new ATtiny13Simulation();
        Func<AvrTestSimulation, GpioPort> b = s => ((ATtiny13Simulation)s).PortB;
        Pin[] pins =
        [
            new("PB1", tiny, b, 1, 0x36, 0x35, 0x02, 0x5B, 0x20, 0x5A, 0x20, 0x5B, 0x40, 0, 0x34, 0x02),
            new("PB0", tiny, b, 0, 0x36, 0x35, 0x01, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x01),
            new("PB2", tiny, b, 2, 0x36, 0x35, 0x04, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x04),
        ];
        var failures = pins.SelectMany(p => Walk(p, Tiny85Modes)).ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    // The pins the fuses and ASSR take. ATmega328P Table 14-4: PB6 with a crystal ("INTRC" barred: DIEOE 1, DIEOV
    // "INTRC • AS2" = 0) and with AS2 on the RC oscillator, PB7 with AS2 and EXCLK (DIEOV "(INTRC + EXTCK) • AS2", AS2
    // barred); Table 14-7 and 14.3.2: PC6 as RESET ("PINC6 will all read 0"). ATtiny84 Table 10-9: PB1 with a crystal
    // (DIEOV "EXT_OSC • PCINT9 • PCIE1", EXT_OSC barred); Table 10-8: PB3 as RESET (DIEOV "DEBUGWIRE_ENABLE + (RSTDISBL •
    // PCINT11 • PCIE1)"). ATtiny85 Table 10-4: PB3 and PB4 with a crystal have no override, so their input follows the
    // other terms; PB5 as RESET ("digital input ... deactivated").
    [Test(Description = "The taken pins: their rows' input enables against every combination of the other terms")]
    public void TakenPins()
    {
        Func<AvrTestSimulation> uno = () => new ArduinoUnoSimulation();
        Func<AvrTestSimulation> t84 = () => ATtinyX4Simulation.ATtiny84();
        Func<AvrTestSimulation> t85 = () => new ATtiny85Simulation();
        Func<AvrTestSimulation, GpioPort> unoB = s => ((ArduinoUnoSimulation)s).PortB;
        Func<AvrTestSimulation, GpioPort> unoC = s => ((ArduinoUnoSimulation)s).PortC;
        Func<AvrTestSimulation, GpioPort> b84 = s => ((ATtinyX4Simulation)s).PortB;
        Func<AvrTestSimulation, GpioPort> b85 = s => ((ATtiny85Simulation)s).PortB;
        Action<AvrTestSimulation> rc = s => ((ArduinoUnoSimulation)s).SelfProgramming.LowFuse = 0xE2;
        (Pin Pin, Mode[] Modes)[] pins =
        [
            (new("Uno PB6, crystal", uno, unoB, 6, 0x23, 0x6B, 0x40, 0x68, 0x01, 0x3B, 0x01, 0, 0, 0, 0, 0) { InputOff = true }, MegaModes),
            (new("Uno PB6, AS2", uno, unoB, 6, 0x23, 0x6B, 0x40, 0x68, 0x01, 0x3B, 0x01, 0, 0, 0, 0, 0)
                { Fuses = s => { rc(s); s.Cpu.WriteData(0xB6, 0x20); }, InputOff = true }, MegaModes),
            (new("Uno PB7, AS2 and EXCLK", uno, unoB, 7, 0x23, 0x6B, 0x80, 0x68, 0x01, 0x3B, 0x01, 0, 0, 0, 0, 0)
                { Fuses = s => { rc(s); s.Cpu.WriteData(0xB6, 0x40); s.Cpu.WriteData(0xB6, 0x60); }, InputOff = true }, MegaModes),
            (new("Uno PC6, RESET", uno, unoC, 6, 0x26, 0x6C, 0x40, 0x68, 0x02, 0x3B, 0x02, 0, 0, 0, 0, 0) { InputOff = true }, MegaModes),
            (new("ATtiny84 PB1, crystal", t84, b84, 1, 0x36, 0x40, 0x02, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0, 0)
                { Fuses = s => ((ATtinyX4Simulation)s).SelfProgramming.LowFuse = 0xFF, InputOff = true }, Tiny84Modes),
            (new("ATtiny84 PB3, RESET", t84, b84, 3, 0x36, 0x40, 0x08, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0, 0) { InputOff = true }, Tiny84Modes),
            (new("ATtiny84 PB0, external clock", t84, b84, 0, 0x36, 0x40, 0x01, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0, 0)
                { Fuses = s => ((ATtinyX4Simulation)s).SelfProgramming.LowFuse = 0xE0, ClockInput = true }, Tiny84Modes),
            (new("ATtiny85 PB3, crystal", t85, b85, 3, 0x36, 0x35, 0x08, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x08)
                { Fuses = s => ((ATtiny85Simulation)s).SelfProgramming.LowFuse = 0xFF }, Tiny85Modes),
            (new("ATtiny85 PB4, crystal", t85, b85, 4, 0x36, 0x35, 0x10, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x10)
                { Fuses = s => ((ATtiny85Simulation)s).SelfProgramming.LowFuse = 0xFF }, Tiny85Modes),
            (new("ATtiny85 PB5, RESET", t85, b85, 5, 0x36, 0x35, 0x20, 0x5B, 0x20, 0x5A, 0x20, 0, 0, 0, 0x34, 0x20) { InputOff = true }, Tiny85Modes),
        ];
        var failures = pins.SelectMany(p => Walk(p.Pin, p.Modes)).ToList();
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }
}
