using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapters 8 to 11, fifth audit pass: every count of clock cycles of those chapters checked again by
/// firmware on the Uno preset, against the model of time (an access in the second cycle of a load or store, a write landing at
/// the end of its cycle), with the write by OUT where OUT reaches the register and by STS, and the read by IN and by LDS.
/// </summary>
[TestFixture]
public class Mega328Audit5SystemCycleTests
{
    static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    // ---- 8.3.1, Figure 8-4: the access of a load or store is in its second cycle ----

    [Test(Description = "8.3.1: \"The internal data SRAM access is performed in two clkCPU cycles as described in Figure 8-4\" (the data is " +
                        "read or written in T2): TCNT0 at clk/1 read by IN in cycle C, by LDS in C + 1 and C + 2, by IN in C + 3 reads " +
                        "v, v + 2, v + 3: the LDS samples in its second cycle")]
    public void Lds_ReadsInItsSecondCycle()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 1
            out 0x25, r16       ; TCCR0B: clk/1
            nop
            nop
            in r17, 0x26        ; TCNT0
            lds r18, 0x46
            in r19, 0x26
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[18] - uno.Data[17], Is.EqualTo(2), "IN in C, LDS in C + 1 and C + 2");
            Assert.That(uno.Data[19] - uno.Data[18], Is.EqualTo(1), "LDS to the IN in C + 3");
        });
    }

    [TestCase("nop\nout 0x25, r16", TestName = "Figure 8-4: OUT in cycle 2")]
    [TestCase("sts 0x45, r16", TestName = "Figure 8-4: STS in cycles 1 and 2 writes in 2")]
    [TestCase("ldi r26, 0x45\nldi r27, 0\nst X, r16", TestName = "Figure 8-4: ST X in cycles 3 and 4 writes in 4")]
    [Description("8.3.1, Figure 8-4: the write strobe of a store is in its second cycle. TCCR0B written to clk/1 by OUT or by a store " +
                 "whose second cycle is the OUT's cycle (the ST two cycles later, read two cycles later): an IN of TCNT0 the same " +
                 "number of cycles after reads the same count")]
    public void Store_WritesInItsSecondCycle(string write)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm("ldi r16, 1\n" + write + "\nin r17, 0x26\nbreak");
        uno.RunToBreak();
        var reference = new ArduinoUnoSimulation();
        reference.WithAsm("ldi r16, 1\nnop\nout 0x25, r16\nin r17, 0x26\nbreak");
        reference.RunToBreak();
        Assert.That(uno.Data[17], Is.EqualTo(reference.Data[17]));
    }

    // ---- 8.4.1 and 8.6.3: the EEPROM halts and windows ----

    [TestCase("out 0x1f, r16", "in r20, 0x20", 1, TestName = "8.4.1 EERE by OUT: 1 + 4 cycles, data for the IN")]
    [TestCase("sts 0x3f, r16", "lds r20, 0x40", 2, TestName = "8.4.1 EERE by STS: 2 + 4 cycles, data for the LDS")]
    [TestCase("sbi 0x1f, 0", "in r20, 0x20", 2, TestName = "8.4.1 EERE by SBI: 2 + 4 cycles, data for the IN")]
    [Description("8.4.1: \"When the EEPROM is read, the CPU is halted for four clock cycles before the next instruction is executed\"; " +
                 "8.6.3 EERE: \"The EEPROM read access takes one instruction, and the requested data is available immediately\"")]
    public void EepromRead_HaltsFourCycles(string write, string read, int own)
    {
        var uno = new ArduinoUnoSimulation();
        uno.Eeprom.Backend.WriteMemory(7, 0x5A);
        uno.WithAsm($"ldi r16, 7\nout 0x21, r16\nldi r16, 1\n{write}\n{read}\nbreak");
        uno.RunInstructions(3);
        var before = uno.Cpu.Cycles;
        uno.RunInstructions(1);
        var taken = uno.Cpu.Cycles - before;
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(taken, Is.EqualTo((ulong)(own + 4)));
            Assert.That(uno.Data[20], Is.EqualTo(0x5A));
        });
    }

    [TestCase("out 0x1f, r17", 1, TestName = "8.4.1 EEPE by OUT: 1 + 2 cycles")]
    [TestCase("sts 0x3f, r17", 2, TestName = "8.4.1 EEPE by STS: 2 + 2 cycles")]
    [TestCase("sbi 0x1f, 1", 2, TestName = "8.4.1 EEPE by SBI: 2 + 2 cycles")]
    [Description("8.4.1: \"When the EEPROM is written, the CPU is halted for two clock cycles before the next instruction is executed\"; " +
                 "8.6.3 EEPE: \"When EEPE has been set, the CPU is halted for two cycles before the next instruction is executed\"")]
    public void EepromWrite_HaltsTwoCycles(string write, int own)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 4\nldi r17, 2\nout 0x1f, r16\n{write}\nbreak");
        uno.RunInstructions(3);
        var before = uno.Cpu.Cycles;
        uno.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.Cycles - before, Is.EqualTo((ulong)(own + 2)));
            Assert.That(uno.Data[0x3f] & 0x02, Is.EqualTo(0x02), "the write is in progress");
        });
    }

    // EEMPE by OUT in cycle C; EEPE by OUT in C + 1 + nops, or by STS whose write is in C + 2 + nops
    [TestCase("out 0x1f, r17", 3, true, TestName = "8.6.3 EEPE by OUT in C + 4: written")]
    [TestCase("out 0x1f, r17", 4, false, TestName = "8.6.3 EEPE by OUT in C + 5: no write")]
    [TestCase("sts 0x3f, r17", 2, true, TestName = "8.6.3 EEPE by STS writing in C + 4: written")]
    [TestCase("sts 0x3f, r17", 3, false, TestName = "8.6.3 EEPE by STS writing in C + 5: no write")]
    [Description("8.6.3 EEMPE: \"When EEMPE is set, setting EEPE within four clock cycles will write data to the EEPROM at the selected " +
                 "address\"; step 6: \"Within four clock cycles after setting EEMPE, write a logical one to EEPE\" (the house reading: the " +
                 "second write up to the fourth cycle after the first)")]
    public void Eempe_WindowOfFourCycles(string eepe, int nops, bool writes)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 4\nldi r17, 2\nout 0x1f, r16\n{Nops(nops)}{eepe}\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[0x3f] & 0x02, Is.EqualTo(writes ? 0x02 : 0));
    }

    [TestCase("in r20, 0x1f", 2, 0x04, TestName = "8.6.3 EEMPE read by IN in C + 3: one")]
    [TestCase("in r20, 0x1f", 3, 0x04, TestName = "8.6.3 EEMPE read by IN in C + 4: one")]
    [TestCase("in r20, 0x1f", 4, 0, TestName = "8.6.3 EEMPE read by IN in C + 5: zero")]
    [TestCase("lds r20, 0x3f", 2, 0x04, TestName = "8.6.3 EEMPE read by LDS in C + 4: one")]
    [TestCase("lds r20, 0x3f", 3, 0, TestName = "8.6.3 EEMPE read by LDS in C + 5: zero")]
    [Description("8.6.3 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock cycles\": " +
                 "written by OUT in C, it reads one through C + 4")]
    public void Eempe_ClearedAfterFourCycles(string read, int nops, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 4\nout 0x1f, r16\n{Nops(nops)}{read}\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x04, Is.EqualTo(expected));
    }

    // EEPE written in cycle C by OUT or by STS (its second cycle); EEPE read in the cycle `offset` from C + 1 + 3.4 ms
    [TestCase("out 0x1f, r18", "in r17, 0x1f", -1, 0x02, TestName = "Table 8-1 OUT, IN: EEPE set in the cycle before the end")]
    [TestCase("out 0x1f, r18", "in r17, 0x1f", 0, 0, TestName = "Table 8-1 OUT, IN: EEPE clear in the cycle of the end")]
    [TestCase("out 0x1f, r18", "lds r17, 0x3f", -1, 0x02, TestName = "Table 8-1 OUT, LDS: EEPE set in the cycle before the end")]
    [TestCase("out 0x1f, r18", "lds r17, 0x3f", 0, 0, TestName = "Table 8-1 OUT, LDS: EEPE clear in the cycle of the end")]
    [TestCase("sts 0x3f, r18", "in r17, 0x1f", -1, 0x02, TestName = "Table 8-1 STS, IN: EEPE set in the cycle before the end")]
    [TestCase("sts 0x3f, r18", "in r17, 0x1f", 0, 0, TestName = "Table 8-1 STS, IN: EEPE clear in the cycle of the end")]
    [TestCase("sts 0x3f, r18", "in r17, 0x1f", 1, 0, TestName = "Table 8-1 STS, IN: EEPE clear in the cycle after the end")]
    [Description("Table 8-1: atomic erase and write, 3.4 ms (54,400 cycles at 16 MHz), counted from the landing of the EEPE write; 8.6.3: " +
                 "\"When the write access time has elapsed, the EEPE bit is cleared by hardware\"")]
    public void EepromWrite_EndsAtTheLandingPlusTheProgrammingTime(string write, string read, int offset, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x04\nldi r18, 0x02\nout 0x1f, r16\n{write}\n{read}\nbreak");
        uno.RunInstructions(3);
        var c = uno.Cpu.Cycles + (write.StartsWith("sts") ? 1UL : 0UL);
        uno.RunInstructions(1);
        var readCycle = (ulong)((long)(c + 1 + 54_400) + offset);
        var readStart = readCycle - (read.StartsWith("lds") ? 1UL : 0UL);
        Assert.That(uno.Cpu.Cycles, Is.LessThan(readStart), "the halt is over before the read");
        uno.Cpu.Cycles = readStart;
        uno.Cpu.Tick();
        uno.RunInstructions(1);
        Assert.That(uno.Data[17] & 0x02, Is.EqualTo(expected));
    }

    // ---- 9.11 and 9.12.2: CLKPCE ----

    // CLKPCE by STS writing in cycle C; CLKPS by STS writing in C + 2 + nops
    [TestCase(2, 0x01, TestName = "9.11 CLKPS written in C + 4: taken")]
    [TestCase(3, 0x00, TestName = "9.11 CLKPS written in C + 5: refused")]
    [Description("9.11 step 2: \"Within four cycles, write the desired value to CLKPS while writing a zero to CLKPCE\"; CLKPR is reached by " +
                 "STS only (0x61)")]
    public void Clkps_WindowOfFourCycles(int nops, int clkps)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x80\nldi r17, 0x01\nsts 0x61, r16\n{Nops(nops)}sts 0x61, r17\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[0x61] & 0x0f, Is.EqualTo(clkps));
    }

    [TestCase(1, 0x80, TestName = "9.12.2 CLKPCE read by LDS in C + 3: one")]
    [TestCase(2, 0x80, TestName = "9.12.2 CLKPCE read by LDS in C + 4: one")]
    [TestCase(3, 0x00, TestName = "9.12.2 CLKPCE read by LDS in C + 5: zero")]
    [Description("9.12.2: \"CLKPCE is cleared by hardware four cycles after it is written\"")]
    public void Clkpce_ClearedFourCyclesAfterTheWrite(int nops, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x80\nsts 0x61, r16\n{Nops(nops)}lds r20, 0x61\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x80, Is.EqualTo(expected));
    }

    // ---- 10.11.2: BODS ----

    // BODS | BODSE written in C; BODS alone in C + 1 + nops (OUT) or C + 2 + nops (STS); MCUCR read by IN in the next cycle
    [TestCase("out 0x35, r17", 3, 0x40, TestName = "10.11.2 BODS by OUT in C + 4: set")]
    [TestCase("out 0x35, r17", 4, 0x00, TestName = "10.11.2 BODS by OUT in C + 5: not set")]
    [TestCase("sts 0x55, r17", 2, 0x40, TestName = "10.11.2 BODS by STS writing in C + 4: set")]
    [TestCase("sts 0x55, r17", 3, 0x00, TestName = "10.11.2 BODS by STS writing in C + 5: not set")]
    [Description("10.11.2: \"To disable BOD in relevant sleep modes, both BODS and BODSE must first be set to one. Then, to set the BODS bit, " +
                 "BODS must be set to one and BODSE must be set to zero within four clock cycles\"")]
    public void Bods_WindowOfFourCycles(string second, int nops, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x60\nldi r17, 0x40\nout 0x35, r16\n{Nops(nops)}{second}\nin r20, 0x35\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x40, Is.EqualTo(expected));
    }

    [TestCase("in r20, 0x35", 2, 0x40, TestName = "10.11.2 BODS read by IN in D + 3: one")]
    [TestCase("in r20, 0x35", 3, 0x00, TestName = "10.11.2 BODS read by IN in D + 4: zero")]
    [TestCase("lds r20, 0x55", 1, 0x40, TestName = "10.11.2 BODS read by LDS in D + 3: one")]
    [TestCase("lds r20, 0x55", 2, 0x00, TestName = "10.11.2 BODS read by LDS in D + 4: zero")]
    [Description("10.11.2: \"The BODS bit is automatically cleared after three clock cycles\": set by OUT in D, it reads one through D + 3")]
    public void Bods_ClearedAfterThreeCycles(string read, int nops, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x60\nldi r17, 0x40\nout 0x35, r16\nout 0x35, r17\n{Nops(nops)}{read}\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x40, Is.EqualTo(expected));
    }

    // Cycles from an INT0 low level to its interrupt response, power-down on the calibrated RC oscillator, with BODS set by OUT in D
    // and SLEEP in D + 1 + nops
    static long BodsWakeLatency(int nops)
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        Assert.That(uno.SelfProgramming.ExtendedFuse & 0x07, Is.Not.EqualTo(0x07), "BODLEVEL: the BOD is enabled");
        uno.WithAsm($@"
            rjmp main
.org 0x04
            reti
.org 0x100
main:       ldi r16, 1
            out 0x1d, r16       ; INT0, low level
            ldi r16, 0x05       ; power-down, SE
            out 0x33, r16
            ldi r16, 0x60
            ldi r17, 0x40
            sei
            out 0x35, r16
            out 0x35, r17
            {Nops(nops)}
            sleep
loop:       rjmp loop");
        ulong dispatched = 0;
        uno.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = uno.Cpu.Cycles; };
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        var low = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(2);
        Assert.That(dispatched, Is.Not.Zero, "woken");
        return (long)(dispatched - low);
    }

    [Test(Description = "10.11.2: \"A sleep instruction must be executed while BODS is active in order to turn off the BOD for the actual " +
                        "sleep mode. The BODS bit is automatically cleared after three clock cycles\"; 10.2: \"When the BOD has been disabled, " +
                        "the wake-up time from sleep mode will be approximately 60 µs\" (960 cycles at 16 MHz): SLEEP in D + 3 after BODS set " +
                        "by OUT in D turns the BOD off, SLEEP in D + 4 does not")]
    public void Sleep_InTheThirdCycleAfterBods_TurnsTheBodOff()
    {
        var third = BodsWakeLatency(2);
        var fourth = BodsWakeLatency(3);
        Assert.Multiple(() =>
        {
            Assert.That(third, Is.InRange(900, 1100), "SLEEP in D + 3: about 60 µs");
            Assert.That(fourth, Is.LessThan(20), "SLEEP in D + 4: the 6 CK start-up");
        });
    }

    // ---- 11.8.2 and 11.9.2: WDCE, the time-out and the reset pulse ----

    // WDCE | WDE by STS writing in C; WDE | WDP2:0 by STS writing in C + 2 + nops
    [TestCase(2, 0x07, TestName = "11.8.2 WDP written in C + 4: taken")]
    [TestCase(3, 0x00, TestName = "11.8.2 WDP written in C + 5: refused")]
    [Description("11.8.2 step 2: \"Within the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired, but with the " +
                 "WDCE bit cleared\"; WDTCSR is reached by STS only (0x60)")]
    public void Wdp_WindowOfFourCycles(int nops, int wdp)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x18\nldi r17, 0x0f\nsts 0x60, r16\n{Nops(nops)}sts 0x60, r17\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[0x60] & 0x07, Is.EqualTo(wdp));
    }

    [TestCase(1, 0x10, TestName = "11.9.2 WDCE read by LDS in C + 3: one")]
    [TestCase(2, 0x10, TestName = "11.9.2 WDCE read by LDS in C + 4: one")]
    [TestCase(3, 0x00, TestName = "11.9.2 WDCE read by LDS in C + 5: zero")]
    [Description("11.9.2 WDCE: \"Once written to one, hardware will clear WDCE after four clock cycles\"")]
    public void Wdce_ClearedAfterFourCycles(int nops, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($"ldi r16, 0x18\nsts 0x60, r16\n{Nops(nops)}lds r20, 0x60\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 0x10, Is.EqualTo(expected));
    }

    [TestCase(-1, 0, TestName = "T11-2 WDIF read by LDS in the cycle before the time-out: clear")]
    [TestCase(0, 0x80, TestName = "T11-2 WDIF read by LDS in the cycle of the time-out: set")]
    [TestCase(1, 0x80, TestName = "T11-2 WDIF read by LDS in the cycle after the time-out: set")]
    [Description("11.8.2: \"The Watchdog Timer (WDT) is a timer counting cycles of a separate on-chip 128kHz oscillator\"; Table 11-2: WDP 0000, " +
                 "2K cycles, 16 ms (256,000 CPU cycles at 16 MHz); 11.9.2: \"WDIF is set when a time-out occurs in the Watchdog Timer and " +
                 "the Watchdog Timer is configured for interrupt\". WDIE written by STS in its second cycle C: the time-out from C + 1")]
    public void WatchdogTimeOut_CountsFromTheLandingOfSts(int offset, int expected)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm("ldi r16, 0x40\nsts 0x60, r16\nlds r17, 0x60\nbreak");
        uno.RunInstructions(1);
        var c = uno.Cpu.Cycles + 1;
        uno.RunInstructions(1);
        var readCycle = (ulong)((long)(c + 1 + 256_000) + offset);
        uno.Cpu.Cycles = readCycle - 1;
        uno.Cpu.Tick();
        uno.RunInstructions(1);
        Assert.That(uno.Data[17] & 0x80, Is.EqualTo(expected));
    }

    [Test(Description = "11.6: \"When the Watchdog times out, it will generate a short reset pulse of one CK cycle duration. On the falling edge " +
                        "of this pulse, the delay timer starts counting the Time-out period tTOUT\"; Table 9-4, CKSEL 1111, SUT 11: 16K CK and " +
                        "14CK + 65 ms. WDE written by STS in its second cycle C: the reset at C + 1 + 256,000, the release one CK and tTOUT later")]
    public void WatchdogReset_OneCkPulseThenTheTimeOut()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm("ldi r16, 0x08\nsts 0x60, r16\nloop: rjmp loop");
        var passes = new List<(ulong Cycle, bool InReset)>();
        uno.Cpu.OnPeripheralReset += () => passes.Add((uno.Cpu.EventCycle, uno.Cpu.InReset));
        uno.RunInstructions(1);
        var c = uno.Cpu.Cycles + 1;
        var tTout = (ulong)uno.Cpu.ResetDelayCycles;
        // tTOUT's own value (16K CK + 19 CK + 65 ms by DS80000855C 3.1.1) is pinned in Mega328Audit5ResetDelayClarificationFindingTests
        Assert.That(tTout, Is.GreaterThan(16_384UL + 1_024_000), "CKSEL 1111, SUT 11 at 16 MHz");
        while (passes.Count < 2) uno.RunCycles(363);
        Assert.Multiple(() =>
        {
            Assert.That(passes[0].Cycle, Is.EqualTo(c + 1 + 256_000), "the time-out");
            Assert.That(passes[1].Cycle, Is.EqualTo(passes[0].Cycle + 1 + tTout), "the pulse, then tTOUT");
            Assert.That(uno.Data[0x54] & 0x08, Is.EqualTo(0x08), "WDRF");
        });
    }

    // ---- 10.1: the four cycles of halt after a wake-up with no start-up time ----

    [Test(Description = "10.1: \"If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is then halted for " +
                        "four cycles in addition to the start-up time\"; Table 10-1: the main clock source runs in idle, so no start-up; the " +
                        "interrupt response takes four cycles (7.7.1). From the cycle the INT0 level is dated: 4 of halt, 4 of response. " +
                        "The level is dated ahead: an undated one is seen a cycle late (Mega328Audit5InterruptHostEdgeSleepFindingTests)")]
    public void IdleWakeUp_IsFourCyclesBeforeTheResponse()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            rjmp main
.org 0x04
            reti
.org 0x100
main:       ldi r16, 1
            out 0x1d, r16       ; INT0, low level
            ldi r16, 0x01       ; idle, SE
            out 0x33, r16
            sei
loop:       sleep
            rjmp loop");
        ulong dispatched = 0;
        uno.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = uno.Cpu.Cycles + 4; };
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True);
        var low = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, low);
        uno.RunMilliseconds(1);
        Assert.That((long)(dispatched - low), Is.EqualTo(4 + 4));
    }
}
