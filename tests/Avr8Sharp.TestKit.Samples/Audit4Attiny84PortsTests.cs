using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapters 9 (Interrupts) and 10 (I/O Ports), on the ATtiny84 preset: the statements the earlier
/// ledgers cited to tests on other chips.
/// </summary>
[TestFixture]
public class Audit4Attiny84PortsTests
{
    const ushort PINA = 0x39, DDRA = 0x3A, PORTA = 0x3B, PINB = 0x36, DDRB = 0x37, PORTB = 0x38;
    const ushort MCUCR = 0x55, GIMSK = 0x5B, GIFR = 0x5A, PCMSK0 = 0x32, PCMSK1 = 0x40;

    static void Step(Cpu cpu, int cycles)
    {
        for (var i = 0; i < cycles; i++) { cpu.Cycles++; cpu.Tick(); }
    }

    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    // INT0 increments r21, PCINT0 r22, PCINT1 r23; each handler reads GIFR into r24
    const string Vectors = @"
            rjmp main
            rjmp int0_isr
            rjmp pcint0_isr
            rjmp pcint1_isr
        int0_isr:
            inc r21
            in r24, 0x3A
            reti
        pcint0_isr:
            inc r22
            in r24, 0x3A
            reti
        pcint1_isr:
            inc r23
            in r24, 0x3A
            reti
        main:
";

    // ---- Chapter 9 ----

    [Test(Description = "9.2: \"The External Interrupts are triggered by the INT0 pin or any of the PCINT11:0 pins. Observe that, if enabled, the " +
                        "interrupts will trigger even if the INT0 or PCINT11:0 pins are configured as outputs\"; 9.3.3 PCIF1/PCIF0: \"the flag is " +
                        "cleared when the interrupt routine is executed\": firmware toggling its own output pin runs its group's vector")]
    public void PinChangeOnAnOutputRunsTheVector([Range(0, 11)] int pcint)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0x5F;    // RSTDISBL programmed: PB3 is PCINT11
        var pin = pcint & 7;
        var (ddr, port, mask) = pcint < 8 ? (0x1A, 0x1B, 0x12) : (0x17, 0x18, 0x20);
        sim.WithAsm(Vectors + $@"
            ldi r16, 0x{1 << pin:X2}
            out 0x{mask:X2}, r16    ; PCMSK
            ldi r16, 0x30
            out 0x3B, r16           ; GIMSK: PCIE1, PCIE0
            sbi 0x{ddr:X2}, {pin}   ; an output
            sei
            sbi 0x{port:X2}, {pin}  ; firmware drives it high
            nop
            nop
            nop
            nop
            nop
            nop
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, pcint < 8 ? 22 : 23), Is.EqualTo(1), "its group's vector");
            Assert.That(R(sim, pcint < 8 ? 23 : 22), Is.Zero, "not the other group's");
            Assert.That(R(sim, 24) & (pcint < 8 ? 0x10 : 0x20), Is.Zero, "the flag cleared by the vector");
        });
    }

    [TestCase(1, true, true, Description = "Table 9-2 ISC01:00 = 01: \"Any logical change on INT0 generates an interrupt request\"")]
    [TestCase(2, false, true, Description = "Table 9-2 ISC01:00 = 10: \"The falling edge of INT0 generates an interrupt request\"")]
    [TestCase(3, true, false, Description = "Table 9-2 ISC01:00 = 11: \"The rising edge of INT0 generates an interrupt request\"")]
    [Description("9.3.1 MCUCR 0x35 (0x55): \"The External Interrupt 0 is activated by the external pin INT0 if the SREG I-flag and the corresponding " +
                 "interrupt mask are set. The level and edges on the external INT0 pin that activate the interrupt are defined in Table 9-2\"; 9.3.3 INTF0: " +
                 "\"When an edge or logic change on the INT0 pin triggers an interrupt request, INTF0 becomes set (one) ... Alternatively, the flag can be " +
                 "cleared by writing a logical one to it\"")]
    public void Int0SenseControlSetsIntf0(int isc, bool rising, bool falling)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, {isc}\nout 0x35, r16\nloop: rjmp loop");
        sim.RunInstructions(2);
        var cpu = sim.Cpu;
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(6);
        var afterRise = cpu.ReadData(GIFR) & 0x40;
        cpu.WriteData(GIFR, 0x00);
        var afterZero = cpu.ReadData(GIFR) & 0x40;
        cpu.WriteData(GIFR, 0x40);
        var afterOne = cpu.ReadData(GIFR) & 0x40;
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(6);
        var afterFall = cpu.ReadData(GIFR) & 0x40;
        Assert.Multiple(() =>
        {
            Assert.That(afterRise != 0, Is.EqualTo(rising), "rising edge");
            Assert.That(afterFall != 0, Is.EqualTo(falling), "falling edge");
            Assert.That(afterZero, Is.EqualTo(afterRise), "writing zero leaves INTF0");
            Assert.That(afterOne, Is.Zero, "writing one clears INTF0");
        });
    }

    [Test(Description = "9.3.3 PCIF0/PCIF1: \"When a logic change on any PCINT pin triggers an interrupt request, PCIF becomes set (one) ... " +
                        "Alternatively, the flag can be cleared by writing a logical one to it\"")]
    public void PcifClearedByWritingOne()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(PCMSK0, 0x01);
        cpu.WriteData(PCMSK1, 0x01);
        sim.PortA.SetPinValue(0, true);
        sim.PortB.SetPinValue(0, true);
        Step(cpu, 4);
        var both = cpu.ReadData(GIFR) & 0x30;
        cpu.WriteData(GIFR, 0x00);
        var afterZero = cpu.ReadData(GIFR) & 0x30;
        cpu.WriteData(GIFR, 0x10);
        var afterPcif0 = cpu.ReadData(GIFR) & 0x30;
        cpu.WriteData(GIFR, 0x20);
        Assert.Multiple(() =>
        {
            Assert.That(both, Is.EqualTo(0x30));
            Assert.That(afterZero, Is.EqualTo(0x30));
            Assert.That(afterPcif0, Is.EqualTo(0x20), "PCIF0 only");
            Assert.That(cpu.ReadData(GIFR) & 0x30, Is.Zero);
        });
    }

    [Test(Description = "9.2.2 Figure 9-1: PCIF rises two clocks after pin_sync, the value PINx reads: firmware writing PA0 (PCINT0, an output) " +
                        "reads the new level in PINA one cycle after the OUT's IN, and PCIF0 two cycles after that")]
    public void PinChangeFlagTwoClocksAfterTheSynchroniser()
    {
        string Program(int io) => @"
            ldi r16, 0x01
            out 0x12, r16       ; PCMSK0: PCINT0
            out 0x1A, r16       ; PA0 an output
            out 0x1B, r16       ; PORTA0 = 1
" + string.Concat(Enumerable.Range(17, 6).Select(k => $"in r{k}, 0x{io:X2}\n")) + "break";
        int[] Bits(AvrTestSimulation sim, int mask) => Enumerable.Range(17, 6).Select(k => (R(sim, k) & mask) != 0 ? 1 : 0).ToArray();
        var pin = ATtinyX4Simulation.ATtiny84();
        pin.WithAsm(Program(0x19)).RunToBreak();
        var flag = ATtinyX4Simulation.ATtiny84();
        flag.WithAsm(Program(0x3A)).RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(Bits(pin, 0x01), Is.EqualTo(new[] { 0, 1, 1, 1, 1, 1 }), "PINA0");
            Assert.That(Bits(flag, 0x10), Is.EqualTo(new[] { 0, 0, 0, 1, 1, 1 }), "PCIF0");
        });
    }

    // Sleeps with the given MCUCR (SE and SM1:0); INT0 or PCINT0 wakes it, r20 counts the instructions after the SLEEP
    static ATtinyX4Simulation Sleeper(byte mcucr, string setup)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Vectors + setup + $@"
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            sei
            sleep
            ldi r20, 1
        loop:
            rjmp loop");
        return sim;
    }

    const string LowLevelInt0 = "ldi r16, 0x40\n out 0x3B, r16\n";
    const string PinChange0 = "ldi r16, 0x01\n out 0x12, r16\n ldi r16, 0x10\n out 0x3B, r16\n";

    [TestCase((byte)0x20, "PCINT0", Description = "9.2: PCINT wakes from idle")]
    [TestCase((byte)0x28, "PCINT0", Description = "9.2: \"Pin change interrupts on PCINT11:0 are detected asynchronously. This implies that these " +
                                                   "interrupts can be used for waking the part also from sleep modes other than Idle mode\": ADC noise reduction")]
    [TestCase((byte)0x30, "PCINT0", Description = "9.2, the same: power-down")]
    [TestCase((byte)0x38, "PCINT0", Description = "9.2, the same: standby")]
    [TestCase((byte)0x20, "INT0", Description = "9.2.1: a low level on INT0 wakes from idle")]
    [TestCase((byte)0x28, "INT0", Description = "9.2.1: \"A low level interrupt on INT0 is detected asynchronously. This means that the interrupt " +
                                                 "source can be used for waking the part also from sleep modes other than Idle\": ADC noise reduction")]
    [TestCase((byte)0x30, "INT0", Description = "9.2.1, the same: power-down")]
    [TestCase((byte)0x38, "INT0", Description = "9.2.1, the same: standby")]
    public void PinChangeAndLowLevelWakeFromEverySleepMode(byte mcucr, string source)
    {
        var int0 = source == "INT0";
        var sim = Sleeper(mcucr, int0 ? LowLevelInt0 : PinChange0);
        sim.PortB.SetPinValue(2, true);
        sim.RunMilliseconds(1);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        if (int0) sim.PortB.SetPinValue(2, false);
        else sim.PortA.SetPinValue(0, true);
        sim.RunMicroseconds(20);
        if (int0) sim.PortB.SetPinValue(2, true);
        sim.RunMicroseconds(20);
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, int0 ? 21 : 22), Is.GreaterThanOrEqualTo(1), "its handler ran (a low level again and again while low)");
            Assert.That(R(sim, 20), Is.EqualTo(1), "back after the SLEEP");
        });
    }

    [TestCase((byte)0x20, true, Description = "9.2: in idle the I/O clock runs and a falling edge on INT0 wakes the chip")]
    [TestCase((byte)0x30, false, Description = "9.2: \"Note that recognition of falling or rising edge interrupts on INT0 requires the presence of an I/O " +
                                                "clock\": a falling edge does not wake the chip from power-down")]
    [TestCase((byte)0x38, false, Description = "9.2, the same in standby (Table 7-1: clkI/O stopped)")]
    public void Int0EdgeNeedsTheIoClock(byte mcucr, bool wakes)
    {
        var sim = Sleeper((byte)(mcucr | 0x02), "ldi r16, 0x40\n out 0x3B, r16\n");     // ISC01:00 = 10, falling edge
        sim.PortB.SetPinValue(2, true);
        sim.RunMilliseconds(1);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(2, false);
        sim.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 21), Is.EqualTo(wakes ? 1 : 0));
            Assert.That(sim.Cpu.IsSleeping, Is.EqualTo(!wakes));
        });
    }

    [TestCase(true, Description = "9.2.1: \"the required level must be held long enough for the MCU to complete the wake-up to trigger the level interrupt\"")]
    [TestCase(false, Description = "9.2.1: \"If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt " +
                                   "will be generated\"; \"If the low level on the interrupt pin is removed before the device has woken up then program " +
                                   "execution will not be diverted to the interrupt service routine but continue from the instruction following the SLEEP command\"")]
    public void LowLevelGoneBeforeTheStartUpWakesWithoutAnInterrupt(bool held)
    {
        var sim = Sleeper(0x30, LowLevelInt0);
        sim.SelfProgramming.LowFuse = 0xFF;     // crystal, CKSEL 1111 SUT 11: 16K CK from power-down
        Assert.That(sim.Cpu.OscillatorStartUpCycles, Is.GreaterThan(1000));
        sim.PortB.SetPinValue(2, true);
        sim.RunMilliseconds(1);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(20);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "still starting up");
        if (!held) sim.PortB.SetPinValue(2, true);
        sim.RunCycles(sim.Cpu.OscillatorStartUpCycles + 100);
        if (held) sim.PortB.SetPinValue(2, true);
        sim.RunCycles(100);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.IsSleeping, Is.False, "woken");
            Assert.That(R(sim, 21) != 0, Is.EqualTo(held), "the handler");
            Assert.That(R(sim, 20), Is.EqualTo(1), "the instruction after the SLEEP");
        });
    }

    // ---- Chapter 10 ----

    [TestCase(0, 0, 0, PinState.Input, Description = "Table 10-1 row 0 0 X: input, no pull-up, tri-state")]
    [TestCase(0, 0, 1, PinState.Input, Description = "Table 10-1 row 0 0 X")]
    [TestCase(0, 1, 0, PinState.InputPullup, Description = "Table 10-1 row 0 1 0: input with pull-up; 10.1.1 \"If PORTxn is written logic one when the pin " +
                                                           "is configured as an input pin, the pull-up resistor is activated\"")]
    [TestCase(0, 1, 1, PinState.Input, Description = "Table 10-1 row 0 1 1: tri-state; 10.3.1 PUD (bit 6): \"When this bit is written to one, the pull-ups " +
                                                     "in the I/O ports are disabled even if the DDxn and PORTxn Registers are configured to enable the pull-ups\"")]
    [TestCase(1, 0, 0, PinState.Low, Description = "Table 10-1 row 1 0 X: output low; 10.1.1 \"If DDxn is written logic one, Pxn is configured as an output " +
                                                   "pin\"; \"If PORTxn is written logic zero when the pin is configured as an output pin, the port pin is driven low\"")]
    [TestCase(1, 0, 1, PinState.Low, Description = "Table 10-1 row 1 0 X")]
    [TestCase(1, 1, 0, PinState.High, Description = "Table 10-1 row 1 1 X: output high; 10.1.1 \"To switch the pull-up resistor off, PORTxn has to be " +
                                                    "written logic zero or the pin has to be configured as an output pin\"")]
    [TestCase(1, 1, 1, PinState.High, Description = "Table 10-1 row 1 1 X")]
    public void PortPinConfigurations(int ddxn, int portxn, int pud, PinState expected)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var d = ddxn * 0xFF;
        var p = portxn * 0xFF;
        sim.WithAsm($@"
            ldi r16, 0x{pud * 0x40:X2}
            out 0x35, r16       ; MCUCR: PUD
            ldi r16, 0x{p:X2}
            out 0x1B, r16
            out 0x18, r16
            ldi r16, 0x{d:X2}
            out 0x1A, r16
            out 0x17, r16
            break");
        sim.RunToBreak();
        var states = Enumerable.Range(0, 8).Select(n => sim.PortA.GetPinState((byte)n))
            .Concat(Enumerable.Range(0, 3).Select(n => sim.PortB.GetPinState((byte)n))).ToArray();
        Assert.That(states, Is.All.EqualTo(expected));
    }

    [Test(Description = "10: \"The direction of one port pin can be changed without unintentionally changing the direction of any other pin with the SBI and " +
                        "CBI instructions. The same applies when changing drive value (if configured as output) or enabling/disabling of pull-up resistors\"; " +
                        "22 note 2 / Table 23: SBI and CBI on the I/O registers 0x00 to 0x1F, two cycles each")]
    public void SbiAndCbiTouchOneBitOfDdrAndPort()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0xA5
            out 0x1A, r16
            out 0x1B, r16
            ldi r16, 0x05
            out 0x17, r16
            out 0x18, r16
            sbi 0x1A, 1
            cbi 0x1A, 0
            sbi 0x1B, 6
            cbi 0x1B, 7
            sbi 0x17, 1
            cbi 0x18, 2
            sbi 0x13, 7         ; GPIOR0
            cbi 0x1F, 0         ; EEARH, the last address SBI and CBI reach
            in r17, 0x1A
            in r18, 0x1B
            in r19, 0x17
            in r20, 0x18
            in r21, 0x13
            break");
        sim.RunInstructions(6);
        var steps = new List<ulong>();
        for (var i = 0; i < 8; i++)
        {
            var c = sim.Cpu.Cycles;
            sim.RunInstructions(1);
            steps.Add(sim.Cpu.Cycles - c);
        }
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(steps, Is.All.EqualTo(2UL), "SBI, CBI: 2 cycles");
            Assert.That(new[] { R(sim, 17), R(sim, 18), R(sim, 19), R(sim, 20), R(sim, 21) },
                Is.EqualTo(new byte[] { 0xA6, 0x65, 0x07, 0x01, 0x80 }));
        });
    }

    [Test(Description = "10.1.2: \"Writing a logic one to PINxn toggles the value of PORTxn, independent on the value of DDRxn. Note that the SBI instruction " +
                        "can be used to toggle one single bit in a port\"")]
    public void PinWriteTogglesWhateverTheDirection()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0x0F
            out 0x1A, r16       ; PA3:0 outputs, PA7:4 inputs
            ldi r16, 0x11
            out 0x19, r16       ; toggles PORTA4 (input) and PORTA0 (output)
            sbi 0x19, 1         ; toggles PORTA1 only
            sbi 0x16, 0         ; PORTB0
            in r17, 0x1B
            in r18, 0x18
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 17), Is.EqualTo(0x13));
            Assert.That(R(sim, 18), Is.EqualTo(0x01));
            Assert.That(sim.PortA.GetPinState(4), Is.EqualTo(PinState.InputPullup));
            Assert.That(sim.PortA.GetPinState(0), Is.EqualTo(PinState.High));
        });
    }

    [Test(Description = "10.1.1: \"The port pins are tri-stated when reset condition becomes active, even if no clocks are running\"; 10.1.6: \"The simplest " +
                        "method to ensure a defined level of an unused pin, is to enable the internal pull-up. In this case, the pull-up will be disabled during " +
                        "reset\": a watchdog reset leaves every pin an input with no pull-up during the reset time-out")]
    public void PinsAreTriStatedDuringReset()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0x0F
            out 0x1A, r16       ; PA3:0 outputs
            ldi r16, 0xF3
            out 0x1B, r16       ; PA1:0 high, PA3:2 low, PA7:4 pull-ups
            ldi r16, 0x07
            out 0x18, r16       ; PB2:0 pull-ups
            ldi r16, 0x08
            out 0x21, r16       ; WDTCSR: WDE, 16 ms
        loop:
            rjmp loop");
        sim.RunMilliseconds(1);
        Assert.That(sim.PortA.GetPinState(7), Is.EqualTo(PinState.InputPullup));
        Assert.That(sim.PortA.GetPinState(0), Is.EqualTo(PinState.High));
        for (var i = 0; i < 400 && !sim.Cpu.InReset; i++) sim.RunCycles(500);
        Assert.That(sim.Cpu.InReset, Is.True, "in the reset time-out after the watchdog reset");
        var a = Enumerable.Range(0, 8).Select(n => sim.PortA.GetPinState((byte)n));
        var b = Enumerable.Range(0, 3).Select(n => sim.PortB.GetPinState((byte)n));
        Assert.That(a.Concat(b), Is.All.EqualTo(PinState.Input));
    }

    [Test(Description = "10.1.4: \"a single signal transition on the pin will be delayed between ½ and 1½ system clock period depending upon the time of " +
                        "assertion\" (Figure 10-3): a level set by the host between two instructions is read by the second IN after it, not the first " +
                        "(docs/compat/index.md: a read samples at the end of its cycle)")]
    public void ExternalLevelReachesPinaThroughTheSynchroniser()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(string.Concat(Enumerable.Range(17, 4).Select(k => $"in r{k}, 0x19\n")) + "break");
        sim.RunInstructions(1);
        sim.PortA.SetPinValue(3, true);
        sim.RunToBreak();
        Assert.That(Enumerable.Range(17, 4).Select(k => (R(sim, k) >> 3) & 1), Is.EqualTo(new[] { 0, 0, 1, 1 }));
    }

    [Test(Description = "10.1.4 Figure 10-4: \"When reading back a software assigned pin value, a nop instruction must be inserted ... the delay tpd through " +
                        "the synchronizer is one system clock period\": IN right after the OUT reads the old level; the datasheet's code example (PORTA = " +
                        "PA4|PA1|PA0, DDRA = DDA3..0, NOP, IN PINA) reads PA1:0 high, PA3:2 low and PA4 pulled up")]
    public void SoftwareAssignedValueNeedsANop()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0x01
            out 0x1A, r16
            out 0x1B, r16
            in r20, 0x19        ; right after the OUT: old level
            nop
            in r21, 0x19
            ldi r16, (1<<4)|(1<<1)|(1<<0)
            ldi r17, (1<<3)|(1<<2)|(1<<1)|(1<<0)
            out 0x1B, r16
            out 0x1A, r17
            nop
            in r16, 0x19
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 20) & 1, Is.Zero, "OUT then IN");
            Assert.That(R(sim, 21) & 1, Is.EqualTo(1), "OUT, NOP, IN");
            Assert.That(R(sim, 16) & 0x1F, Is.EqualTo(0x13), "the code example");
            Assert.That(sim.PortA.GetPinState(4), Is.EqualTo(PinState.InputPullup));
        });
    }

    [TestCase((ushort)0x50, (byte)0xC0, (ushort)0x53, (byte)0x80, 'B', 2, Description = "10.2.2 PB2 OC0A: \"The PB2 pin has to be configured as an output (DDB2 set (one)) to serve this function\"")]
    [TestCase((ushort)0x50, (byte)0x30, (ushort)0x53, (byte)0x40, 'A', 7, Description = "10.2.1 PA7 OC0B: \"The pin has to be configured as an output (DDA7 set (one)) to serve this function\"; Table 10-4 PA7 DDOE 0")]
    [TestCase((ushort)0x4F, (byte)0xC0, (ushort)0x42, (byte)0x80, 'A', 6, Description = "10.2.1 PA6 OC1A: \"The pin has to be configured as an output (DDA6 set (one)) to serve this function\"")]
    [TestCase((ushort)0x4F, (byte)0x30, (ushort)0x42, (byte)0x40, 'A', 5, Description = "10.2.1 PA5 OC1B: \"The pin has to be configured as an output (DDA5 set (one)) to serve this function\"")]
    public void CompareOutputNeedsItsDataDirectionBit(ushort tccra, byte com, ushort foc, byte focBit, char portName, int pin)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        var port = portName == 'A' ? sim.PortA : sim.PortB;
        var ddr = portName == 'A' ? DDRA : DDRB;
        cpu.WriteData(tccra, com);          // set OCnx on compare match
        cpu.WriteData(foc, focBit);         // force it: OCnx = 1
        var withoutDdr = port.GetPinState((byte)pin);
        cpu.WriteData(ddr, (byte)(1 << pin));
        Assert.Multiple(() =>
        {
            Assert.That(withoutDdr, Is.EqualTo(PinState.Input), "DDxn clear: not driven");
            Assert.That(port.GetPinState((byte)pin), Is.EqualTo(PinState.High), "DDxn set: OCnx on the pin");
        });
    }

    [Test(Description = "10.2.1 PA6 DI/SDA: \"When the USI Three-wire mode is enabled, this pin is not overridden by the USI\" (Table 10-4 PA6: DDOE USIWM1, " +
                        "PVOE (USIWM1 • DDA6) + OC1A enable): in three-wire mode PA6 follows DDA6 and PORTA6")]
    public void Pa6IsThePortsInThreeWireMode()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        var cpu = sim.Cpu;
        cpu.WriteData(0x2D, 0x10);          // USICR: USIWM = 01
        cpu.WriteData(0x2F, 0x00);
        cpu.WriteData(PORTA, 0x40);
        var pullUp = sim.PortA.GetPinState(6);
        cpu.WriteData(DDRA, 0x40);
        var high = sim.PortA.GetPinState(6);
        cpu.WriteData(PORTA, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(pullUp, Is.EqualTo(PinState.InputPullup));
            Assert.That(high, Is.EqualTo(PinState.High));
            Assert.That(sim.PortA.GetPinState(6), Is.EqualTo(PinState.Low));
        });
    }

    // ---- Port B, Tables 10-7 to 10-9 ----

    [TestCase((byte)0xE0, true, false, Description = "Table 10-9, CKSEL 0000 external clock: PB0 PUOE/DDOE/PVOE = EXT_CLOCK, PUOV/DDOV/PVOV 0; PB1 " +
                                                     "EXT_OSC = 0 and 10.2.2 \"When using ... External clock as a Chip clock sources, PB1 serves as an ordinary I/O pin\"")]
    [TestCase((byte)0xE2, false, false, Description = "Table 10-9, CKSEL 0010 8 MHz RC: EXT_CLOCK = EXT_OSC = 0, both ordinary pins; 10.2.2 \"When using " +
                                                      "internal calibratable RC Oscillator as a chip clock source, PB0 serves as an ordinary I/O pin\"")]
    [TestCase((byte)0xE4, false, false, Description = "Table 10-9, CKSEL 0100 128 kHz internal oscillator: neither EXT_CLOCK nor EXT_OSC, both pins the port's")]
    [TestCase((byte)0xE6, true, true, Description = "Table 10-9, CKSEL 0110 low-frequency crystal: EXT_OSC (note 1 \"crystal oscillator or low frequency " +
                                                    "crystal oscillator\") takes PB1 and PB0: no pull-up (PUOV 0), no driver (DDOV 0)")]
    [TestCase((byte)0xE8, true, true, Description = "Table 10-9, CKSEL 1000 crystal: EXT_OSC takes both")]
    [TestCase((byte)0xFF, true, true, Description = "Table 10-9, CKSEL 1111 crystal: EXT_OSC takes both")]
    public void ClockSourceTakesPb0AndPb1(byte lowFuse, bool pb0Taken, bool pb1Taken)
    {
        PinState[] Run(byte ddr, byte port)
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            sim.SelfProgramming.LowFuse = lowFuse;
            sim.Cpu.WriteData(DDRB, ddr);
            sim.Cpu.WriteData(PORTB, port);
            return [sim.PortB.GetPinState(0), sim.PortB.GetPinState(1)];
        }
        var pullUp = Run(0x00, 0x03);
        var high = Run(0x03, 0x03);
        var low = Run(0x03, 0x00);
        Assert.Multiple(() =>
        {
            Assert.That(pullUp[0], Is.EqualTo(pb0Taken ? PinState.Input : PinState.InputPullup), "PB0, pull-up asked for");
            Assert.That(pullUp[1], Is.EqualTo(pb1Taken ? PinState.Input : PinState.InputPullup), "PB1, pull-up asked for");
            Assert.That(high[0], Is.EqualTo(pb0Taken ? PinState.Input : PinState.High), "PB0, output high asked for");
            Assert.That(high[1], Is.EqualTo(pb1Taken ? PinState.Input : PinState.High), "PB1, output high asked for");
            Assert.That(low[0], Is.EqualTo(pb0Taken ? PinState.Input : PinState.Low), "PB0, output low asked for");
            Assert.That(low[1], Is.EqualTo(pb1Taken ? PinState.Input : PinState.Low), "PB1, output low asked for");
        });
    }

    [TestCase((byte)0xE2, 0x03, Description = "Table 10-9 with the RC oscillator: DIEOE PCINT8 • PCIE1 / PCINT9 • PCIE1, DIEOV (/EXT_CLOCK • /EXT_OSC • " +
                                              "PCINT8 • PCIE1) and (/EXT_OSC • PCINT9 • PCIE1): PB0 and PB1 are PCINT8 and PCINT9, and PINB reads them")]
    [TestCase((byte)0xE0, 0x03, Description = "Table 10-9 with an external clock: PB1 (EXT_OSC = 0) is PCINT9 and reads in PINB1, and PB0, whose " +
                                              "DIEOV is EXT_CLOCK • /PWR_DOWN, keeps its input while awake: it carries the clock, reads in PINB0 and is PCINT8")]
    [TestCase((byte)0xFF, 0x00, Description = "Table 10-9 with a crystal: DIEOE = EXT_OSC = 1 and DIEOV = 0 on both pins: the digital input is off, PINB1:0 " +
                                              "read 0 and a level change sets no PCIF1, whatever PCMSK1 and PCIE1 say")]
    public void ClockSourceTakesTheInputsOfPb0AndPb1(byte lowFuse, int seen)
    {
        var flags = new List<int>();
        var reads = new List<int>();
        foreach (var pin in new byte[] { 0, 1 })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            sim.SelfProgramming.LowFuse = lowFuse;
            var cpu = sim.Cpu;
            cpu.WriteData(PCMSK1, 0x03);
            cpu.WriteData(GIMSK, 0x20);     // PCIE1; I clear
            sim.PortB.SetPinValue(pin, true);
            Step(cpu, 4);
            flags.Add(cpu.ReadData(GIFR) & 0x20);
            reads.Add(cpu.ReadData(PINB) & (1 << pin));
        }
        Assert.Multiple(() =>
        {
            for (var pin = 0; pin < 2; pin++)
            {
                var on = (seen >> pin & 1) != 0;
                Assert.That(flags[pin], Is.EqualTo(on ? 0x20 : 0), $"PCIF1 from PB{pin}");
                Assert.That(reads[pin], Is.EqualTo(on ? 1 << pin : 0), $"PINB{pin}");
            }
        });
    }

    [TestCase((byte)0xDF, Description = "10.2.2 PB3 RESET (RSTDISBL unprogrammed): \"Pullup is activated and output driver and digital input are deactivated when " +
                                        "the pin is used as the RESET pin\"; Table 10-8 PB3 PUOE/DDOE/PVOE /RSTDISBL, PUOV 1, DDOV and PVOV 0")]
    [TestCase((byte)0x5F, Description = "Table 10-8 PB3 with RSTDISBL programmed (note 1 \"RSTDISBL is 1 when the Fuse is '0'\"): the overrides are off and PB3 " +
                                        "is an ordinary pin")]
    public void Pb3IsResetUnlessRstdisblIsProgrammed(byte highFuse)
    {
        var reset = highFuse == 0xDF;
        PinState Run(byte ddr, byte port, out int pinb)
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            sim.SelfProgramming.HighFuse = highFuse;
            sim.Cpu.WriteData(DDRB, ddr);
            sim.Cpu.WriteData(PORTB, port);
            Step(sim.Cpu, 3);
            pinb = sim.Cpu.ReadData(PINB) & 0x08;
            return sim.PortB.GetPinState(3);
        }
        var none = Run(0x00, 0x00, out _);
        var pullUp = Run(0x00, 0x08, out var pullUpRead);
        var high = Run(0x08, 0x08, out var highRead);
        var low = Run(0x08, 0x00, out _);
        Assert.Multiple(() =>
        {
            Assert.That(none, Is.EqualTo(reset ? PinState.InputPullup : PinState.Input), "DDB3 0, PORTB3 0");
            Assert.That(pullUp, Is.EqualTo(PinState.InputPullup), "DDB3 0, PORTB3 1");
            Assert.That(high, Is.EqualTo(reset ? PinState.InputPullup : PinState.High), "DDB3 1, PORTB3 1");
            Assert.That(low, Is.EqualTo(reset ? PinState.InputPullup : PinState.Low), "DDB3 1, PORTB3 0");
            Assert.That(pullUpRead, Is.EqualTo(reset ? 0 : 0x08), "PINB3: the digital input off as RESET");
            Assert.That(highRead, Is.EqualTo(reset ? 0 : 0x08));
        });
    }

    [Test(Description = "Table 10-8 PB2 with CKOUT programmed: PUOE CKOUT, PUOV 0 (no pull-up), DDOE CKOUT, DDOV 1 (an output whatever DDB2), PVOE CKOUT, " +
                        "PVOV CKOUT • System Clock; 10.2.2 \"The system clock will be output if the CKOUT Fuse is programmed, regardless of the PORTB2 and DDB2 " +
                        "settings\": every DDB2/PORTB2 setting gives the same driven pin")]
    public void CkoutTakesPb2WhateverDdb2AndPortb2()
    {
        var states = new List<PinState>();
        foreach (var (ddr, port) in new[] { (0, 0), (0, 4), (4, 0), (4, 4) })
        {
            var sim = ATtinyX4Simulation.ATtiny84();
            sim.SelfProgramming.LowFuse = 0xA2;     // CKOUT programmed, 8 MHz RC
            sim.Cpu.WriteData(DDRB, (byte)ddr);
            sim.Cpu.WriteData(PORTB, (byte)port);
            states.Add(sim.PortB.GetPinState(2));
        }
        Assert.Multiple(() =>
        {
            Assert.That(states, Is.All.EqualTo(states[0]));
            Assert.That(states[0], Is.Not.EqualTo(PinState.Input).And.Not.EqualTo(PinState.InputPullup), "driven, no pull-up");
        });
    }

    [Test(Description = "10.3.5-10.3.7: PORTB, DDRB and PINB bits 7:4 are R with initial value 0: a firmware write of 0xFF stores bits 3:0 only, and a one " +
                        "written to PINB7:4 toggles nothing")]
    public void PortBHasFourBits()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.HighFuse = 0x5F;    // RSTDISBL: PB3 is I/O
        sim.WithAsm(@"
            ldi r16, 0xF0
            out 0x16, r16       ; PINB: ones to bits 7:4 only
            in r17, 0x18
            ldi r16, 0xFF
            out 0x17, r16
            out 0x18, r16
            nop
            in r18, 0x17
            in r19, 0x18
            in r20, 0x16
            break");
        sim.RunToBreak();
        Assert.That(new[] { R(sim, 17), R(sim, 18), R(sim, 19), R(sim, 20) }, Is.EqualTo(new byte[] { 0x00, 0x0F, 0x0F, 0x0F }));
    }
}
