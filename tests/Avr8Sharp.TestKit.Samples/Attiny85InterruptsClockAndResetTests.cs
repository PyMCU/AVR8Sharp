using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The ATtiny85 preset against the Interrupts, External Interrupts, System Clock and System Control and Reset chapters
/// of its datasheet (Atmel-2586Q, sections 9, 6 and 8): the vector table row by row, priority, INT0's sense control, the
/// start-up and reset time-out tables of every clock source, the system clock prescaler and the PLL.
/// </summary>
[TestFixture]
public class Attiny85InterruptsClockAndResetTests
{
    // rjmp main at 0, the vectors left erased, main at word 0x10 enables interrupts and waits
    private const string WaitForInterrupt = @"
        rjmp main
    .org 0x20
    main:
        sei
    loop:
        rjmp loop";

    private static IEnumerable<TestCaseData> Vectors()
    {
        TestCaseData V(int number, string source, Action<ATtiny85Simulation> provoke)
            => new TestCaseData(number - 1, provoke).SetName($"Vector_{number}_{source}_at_0x{number - 1:X4}")
                .SetDescription($"Table 9-1 Reset and Interrupt Vectors: {number}, 0x{number - 1:X4}, {source}");
        yield return V(2, "INT0", s => { s.Cpu.WriteData(0x5B, 0x40); s.PortB.SetPinValue(2, false); });
        yield return V(3, "PCINT0", s => { s.Cpu.WriteData(0x35, 0x01); s.Cpu.WriteData(0x5B, 0x20); s.PortB.SetPinValue(0, true); });
        yield return V(4, "TIMER1_COMPA", s => { s.Cpu.WriteData(0x4E, 10); s.Cpu.WriteData(0x59, 0x40); s.Cpu.WriteData(0x50, 0x01); });
        yield return V(5, "TIMER1_OVF", s => { s.Cpu.WriteData(0x59, 0x04); s.Cpu.WriteData(0x50, 0x01); });
        yield return V(6, "TIMER0_OVF", s => { s.Cpu.WriteData(0x59, 0x02); s.Cpu.WriteData(0x53, 0x01); });
        yield return V(7, "EE_RDY", s => s.Cpu.WriteData(0x3C, 0x08));
        yield return V(8, "ANA_COMP", s => { s.Cpu.WriteData(0x28, 0x08); s.Comparator.Ain0Volts = 3; s.Comparator.Ain1Volts = 1; });
        yield return V(9, "ADC", s => s.Cpu.WriteData(0x26, 0xC8));
        yield return V(10, "TIMER1_COMPB", s => { s.Cpu.WriteData(0x4B, 10); s.Cpu.WriteData(0x59, 0x20); s.Cpu.WriteData(0x50, 0x01); });
        yield return V(11, "TIMER0_COMPA", s => { s.Cpu.WriteData(0x49, 10); s.Cpu.WriteData(0x59, 0x10); s.Cpu.WriteData(0x53, 0x01); });
        yield return V(12, "TIMER0_COMPB", s => { s.Cpu.WriteData(0x48, 10); s.Cpu.WriteData(0x59, 0x08); s.Cpu.WriteData(0x53, 0x01); });
        yield return V(13, "WDT", s => s.Cpu.WriteData(0x41, 0x40));
        yield return V(14, "USI_START", s =>
        {
            s.PortB.SetPinValue(2, true);
            s.PortB.SetPinValue(0, true);
            s.Cpu.WriteData(0x2D, 0xA0);     // USISIE, two-wire mode
            s.RunCycles(4);
            s.PortB.SetPinValue(0, false);   // SDA falls while SCL is high
        });
        yield return V(15, "USI_OVF", s =>
        {
            s.Cpu.WriteData(0x2E, 0x0F);     // USICNT = 15
            s.Cpu.WriteData(0x2D, 0x42);     // USIOIE, USICLK strobe: the counter overflows
        });
    }

    [TestCaseSource(nameof(Vectors))]
    public void Each_Source_Has_Its_Vector(int address, Action<ATtiny85Simulation> provoke)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(WaitForInterrupt);
        sim.RunInstructions(1);
        var first = -1;
        sim.Cpu.OnInterruptDispatch += (vector, _) => { if (first < 0) first = vector; };
        provoke(sim);
        sim.RunUntil(_ => first >= 0, 2_000_000);
        Assert.That(first, Is.EqualTo(address));
    }

    [Test]
    [Description("Table 9-1: 1, 0x0000, RESET; 8.1: \"the program starts execution from the Reset Vector\"")]
    public void Reset_Starts_At_Zero()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm("nop\nnop\nnop\nbreak");
        sim.RunToBreak();
        sim.Reset();
        Assert.That(sim.Cpu.Pc, Is.Zero);
    }

    [Test]
    [Description("4.8: \"The lower the address the higher is the priority level. RESET has the highest priority, and next is INT0\"; " +
                 "4.8 \"the Interrupt Flag will be set and remembered until the interrupt is enabled\": pending together, INT0, PCINT0, " +
                 "TIMER0_OVF and EE_RDY are served in vector order")]
    public void Pending_Interrupts_Are_Served_By_Vector_Address()
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            rjmp main
            reti
            reti
            reti
            reti
            reti
            reti
        .org 0x20
        main:
            ldi r16, 0x60
            out 0x3b, r16       ; INT0, PCIE (INT0 any change)
            ldi r16, 0x01
            out 0x15, r16       ; PCMSK: PCINT0
            ldi r16, 0x02
            out 0x39, r16       ; TOIE0
            ldi r16, 0x08
            out 0x1c, r16       ; EERIE
            ldi r16, 0x01
            out 0x33, r16       ; Timer0 clk/1
        wait:
            in r17, 0x38
            sbrs r17, 1         ; TOV0
            rjmp wait
            sei
        loop:
            rjmp loop");
        sim.Cpu.WriteData(0x55, 0x01);      // ISC0 = 01, any change
        sim.RunInstructions(5);             // to the PCMSK write
        sim.PortB.SetPinValue(2, true);     // INTF0
        sim.PortB.SetPinValue(0, true);     // PCIF
        var order = new List<int>();
        sim.Cpu.OnInterruptDispatch += (vector, _) => { if (order.Count < 4) order.Add(vector); };
        sim.RunUntil(_ => order.Count == 4, 10_000);
        Assert.That(order, Is.EqualTo(new[] { 1, 2, 5, 6 }), string.Join(",", order) + $" GIFR {sim.Cpu.ReadData(0x5A):X2} PCMSK {sim.Cpu.ReadData(0x35):X2} GIMSK {sim.Cpu.ReadData(0x5B):X2}");
    }

    [TestCase(0, false, true, TestName = "ISC00_low_level_while_low")]
    [TestCase(1, true, true, TestName = "ISC01_any_change_on_a_rise")]
    [TestCase(1, false, true, TestName = "ISC01_any_change_on_a_fall")]
    [TestCase(2, false, true, TestName = "ISC10_falling_edge_on_a_fall")]
    [TestCase(2, true, false, TestName = "ISC10_falling_edge_not_on_a_rise")]
    [TestCase(3, true, true, TestName = "ISC11_rising_edge_on_a_rise")]
    [TestCase(3, false, false, TestName = "ISC11_rising_edge_not_on_a_fall")]
    [Description("Table 9-2 Interrupt 0 Sense Control: 00 the low level of INT0 generates an interrupt request; 01 any logical change; " +
                 "10 the falling edge; 11 the rising edge")]
    public void Int0_Sense_Control(int isc, bool toHigh, bool interrupts)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(WaitForInterrupt);
        sim.PortB.SetPinValue(2, !toHigh);
        sim.Cpu.WriteData(0x55, (byte)isc);
        sim.RunCycles(20);
        var dispatched = false;
        sim.Cpu.OnInterruptDispatch += (vector, _) => dispatched |= vector == 1;
        sim.Cpu.WriteData(0x5B, 0x40);
        if (isc != 0) sim.Cpu.WriteData(0x5A, 0x40);   // a stale flag of the set-up cleared
        sim.PortB.SetPinValue(2, toHigh);
        sim.RunCycles(100);
        Assert.That(dispatched, Is.EqualTo(interrupts));
    }

    [TestCase(false, TestName = "Level_gone_within_the_instruction")]
    [TestCase(true, TestName = "Level_held_past_the_instruction")]
    [Description("9.3.1: \"If low level interrupt is selected, the low level must be held until the completion of the currently " +
                 "executing instruction to generate an interrupt\"")]
    public void Int0_Low_Level_Must_Last_To_The_End_Of_The_Instruction(bool held)
    {
        var sim = new ATtiny85Simulation();
        sim.WithAsm(@"
            rjmp main
        .org 0x20
        main:
            ldi r16, 0x40
            out 0x3b, r16
            sei
            lpm
            lpm
            lpm
        loop:
            rjmp loop");
        sim.PortB.SetPinValue(2, true);
        sim.RunInstructions(3);
        var dispatched = false;
        sim.Cpu.OnInterruptDispatch += (vector, _) => dispatched |= vector == 1;
        var start = sim.Cpu.Cycles;      // the first LPM runs from here for three cycles
        sim.PortB.SetPinValue(2, false, start + 1);
        sim.PortB.SetPinValue(2, true, start + (held ? 6UL : 2UL));
        sim.RunCycles(20);
        Assert.That(dispatched, Is.EqualTo(held));
    }

    [Test]
    [Description("4.7/6.1.1: clkCPU is the clock of the selected source, here the 8 MHz RC oscillator with CLKPR at 1: one millisecond " +
                 "is 8,000 cycles; Table 6-15: CLKPS 0000 to 1000 divide by 1 to 256")]
    public void Clock_Prescaler_Divides_The_Cpu_Clock()
    {
        var cycles = new List<long>();
        for (var clkps = 0; clkps <= 8; clkps++)
        {
            var sim = new ATtiny85Simulation();
            sim.WithAsm($"ldi r16, 0x80\nldi r17, {clkps}\nout 0x26, r16\nout 0x26, r17\nloop: rjmp loop");
            sim.RunInstructions(4);
            var before = (long)sim.Cpu.Cycles;
            sim.RunMilliseconds(2.56);
            cycles.Add((long)sim.Cpu.Cycles - before);
        }
        Assert.That(cycles, Is.EqualTo(Enumerable.Range(0, 9).Select(n => 20_480L >> n)));
    }

    [TestCase(false, 8, TestName = "PCK_64_MHz")]
    [TestCase(true, 4, TestName = "PCK_32_MHz_with_LSM")]
    [Description("6.1.5: \"The PLL is locked on the RC oscillator ... adjusting the frequency of the internal RC Oscillator to 8 MHz, the fast " +
                 "peripheral clock is 64 MHz\" and \"the low speed mode ... the fast peripheral clock is scaled down to 32 MHz\" (12.3.9 LSM); " +
                 "PLOCK: \"When the PLOCK bit is set, the PLL is locked to the reference clock\"; PCKE \"can only be set, if the PLL has been " +
                 "enabled earlier\": Timer/Counter1 on PCK counts 8 (4) times per 8 MHz CPU cycle")]
    public void Pll_Clocks_Timer1_At_64_Or_32_MHz(bool lsm, int perCycle)
    {
        var sim = new ATtiny85Simulation();
        var cpu = sim.Cpu;
        cpu.WriteData(0x47, (byte)(lsm ? 0x82 : 0x02));      // PLLE (and LSM)
        var lockedAtOnce = cpu.ReadData(0x47) & 0x01;
        sim.RunMicroseconds(200);
        var locked = cpu.ReadData(0x47) & 0x01;
        cpu.WriteData(0x47, (byte)(lsm ? 0x86 : 0x06));      // PCKE
        cpu.WriteData(0x50, 0x01);                           // CS1 = 0001: PCK
        sim.RunCycles(10);
        var a = cpu.ReadData(0x4F);
        sim.RunCycles(10);
        var b = cpu.ReadData(0x4F);
        Assert.Multiple(() =>
        {
            Assert.That(lockedAtOnce, Is.Zero, "PLOCK right after PLLE");
            Assert.That(locked, Is.EqualTo(1), "PLOCK");
            Assert.That((byte)(b - a), Is.EqualTo((byte)(10 * perCycle)));
        });
    }

    // Low fuse, high fuse; start-up from power-down in clock cycles; reset delay at 8 MHz (CK plus the watchdog oscillator's
    // 512 or 8K cycles at 128 kHz, 4 ms = 32,000 and 64 ms = 512,000 CPU cycles)
    private static IEnumerable<TestCaseData> ClockSources()
    {
        TestCaseData F(string table, int low, int high, int startUp, int reset)
            => new TestCaseData(low, high, startUp, reset).SetName($"{table}_low_0x{low:X2}_high_0x{high:X2}")
                .SetDescription($"{table}: low fuse 0x{low:X2}, start-up from power-down {startUp} CK, delay from reset {reset} cycles");
        const int ms4 = 32_000, ms64 = 512_000;
        // Table 6-3, external clock (CKSEL 0000): 6 CK; 14CK, 14CK + 4 ms, 14CK + 64 ms
        yield return F("Table 6-3 SUT 00", 0xC0, 0xDF, 6, 6 + 14);
        yield return F("Table 6-3 SUT 01", 0xD0, 0xDF, 6, 6 + 14 + ms4);
        yield return F("Table 6-3 SUT 10", 0xE0, 0xDF, 6, 6 + 14 + ms64);
        yield return F("Table 6-3 SUT 00 RSTDISBL (no note)", 0xC0, 0x5F, 6, 6 + 14);
        // Table 6-5, PLL (0001): 14CK + 1K/16K CK + 4/64 ms from power-down, 4 ms more from reset
        yield return F("Table 6-5 SUT 00", 0xC1, 0xDF, 14 + 1024 + ms4, 14 + 1024 + ms4 + ms4);
        yield return F("Table 6-5 SUT 01", 0xD1, 0xDF, 14 + 16384 + ms4, 14 + 16384 + ms4 + ms4);
        yield return F("Table 6-5 SUT 10", 0xE1, 0xDF, 14 + 1024 + ms64, 14 + 1024 + ms64 + ms4);
        yield return F("Table 6-5 SUT 11", 0xF1, 0xDF, 14 + 16384 + ms64, 14 + 16384 + ms64 + ms4);
        // Table 6-7, calibrated RC oscillator (0010): 6 CK; 14CK, + 4 ms, + 64 ms; note 1, RSTDISBL makes 14CK into 14CK + 4 ms
        yield return F("Table 6-7 SUT 00", 0xC2, 0xDF, 6, 6 + 14);
        yield return F("Table 6-7 SUT 01", 0xD2, 0xDF, 6, 6 + 14 + ms4);
        yield return F("Table 6-7 SUT 10", 0xE2, 0xDF, 6, 6 + 14 + ms64);
        yield return F("Table 6-7 SUT 00 RSTDISBL note 1", 0xC2, 0x5F, 6, 6 + 14 + ms4);
        yield return F("Table 6-7 SUT 10 RSTDISBL", 0xE2, 0x5F, 6, 6 + 14 + ms64);
        // Table 6-8, ATtiny15 mode (0011): 6, 6, 6, 1 CK; 14CK + 64 ms, + 64 ms, + 4 ms, 14CK (RSTDISBL: 14CK + 4 ms)
        yield return F("Table 6-8 SUT 00", 0xC3, 0xDF, 6, 6 + 14 + ms64);
        yield return F("Table 6-8 SUT 01", 0xD3, 0xDF, 6, 6 + 14 + ms64);
        yield return F("Table 6-8 SUT 10", 0xE3, 0xDF, 6, 6 + 14 + ms4);
        yield return F("Table 6-8 SUT 11", 0xF3, 0xDF, 1, 1 + 14);
        yield return F("Table 6-8 SUT 11 RSTDISBL note 1", 0xF3, 0x5F, 1, 1 + 14 + ms4);
        // Table 6-9, 128 kHz oscillator (0100): as Table 6-7, with the RSTDISBL note
        yield return F("Table 6-9 SUT 00", 0xC4, 0xDF, 6, 6 + 14);
        yield return F("Table 6-9 SUT 01", 0xD4, 0xDF, 6, 6 + 14 + ms4);
        yield return F("Table 6-9 SUT 10", 0xE4, 0xDF, 6, 6 + 14 + ms64);
        yield return F("Table 6-9 SUT 00 RSTDISBL note 1", 0xC4, 0x5F, 6, 6 + 14 + ms4);
        // Table 6-10, low frequency crystal (0110): 1K, 1K, 32K CK; 4 ms, 64 ms, 64 ms, no 14CK
        yield return F("Table 6-10 SUT 00", 0xC6, 0xDF, 1024, 1024 + ms4);
        yield return F("Table 6-10 SUT 01", 0xD6, 0xDF, 1024, 1024 + ms64);
        yield return F("Table 6-10 SUT 10", 0xE6, 0xDF, 32768, 32768 + ms64);
        // Table 6-13, crystal (1000 to 1111), by CKSEL0 and SUT1:0
        yield return F("Table 6-13 CKSEL0 0 SUT 00", 0xC8, 0xDF, 258, 258 + 14 + ms4);
        yield return F("Table 6-13 CKSEL0 0 SUT 01", 0xD8, 0xDF, 258, 258 + 14 + ms64);
        yield return F("Table 6-13 CKSEL0 0 SUT 10", 0xEA, 0xDF, 1024, 1024 + 14);
        yield return F("Table 6-13 CKSEL0 0 SUT 11", 0xFC, 0xDF, 1024, 1024 + 14 + ms4);
        yield return F("Table 6-13 CKSEL0 1 SUT 00", 0xC9, 0xDF, 1024, 1024 + 14 + ms64);
        yield return F("Table 6-13 CKSEL0 1 SUT 01", 0xDB, 0xDF, 16384, 16384 + 14);
        yield return F("Table 6-13 CKSEL0 1 SUT 10", 0xED, 0xDF, 16384, 16384 + 14 + ms4);
        yield return F("Table 6-13 CKSEL0 1 SUT 11", 0xFF, 0xDF, 16384, 16384 + 14 + ms64);
    }

    [TestCaseSource(nameof(ClockSources))]
    public void Clock_Fuses_Give_The_Start_Up_Tables(int low, int high, int startUp, int reset)
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.HighFuse = (byte)high;
        sim.SelfProgramming.LowFuse = (byte)low;
        Assert.That((sim.Cpu.OscillatorStartUpCycles, sim.Cpu.ResetDelayCycles), Is.EqualTo((startUp, reset)));
    }

    [Test]
    [Description("8.5.1 PORF: \"This bit is set if a Power-on Reset occurs. The bit is reset only by writing a logic zero to the flag\"; " +
                 "EXTRF \"is set if an External Reset occurs\": cleared, PORF stays clear through an external reset")]
    public void Porf_Only_At_Power_On()
    {
        var sim = new ATtiny85Simulation();
        var atPowerOn = sim.Cpu.ReadData(0x54);
        sim.Cpu.WriteData(0x54, 0x0F);
        var afterOnes = sim.Cpu.ReadData(0x54);
        sim.Cpu.WriteData(0x54, 0x00);
        sim.Reset();
        Assert.That((atPowerOn, afterOnes, sim.Cpu.ReadData(0x54)), Is.EqualTo(((byte)0x01, (byte)0x01, (byte)0x02)));
    }
}
