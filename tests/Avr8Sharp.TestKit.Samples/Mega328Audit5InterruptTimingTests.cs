using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapters 12 and 13 on the Uno, cycle by cycle against the model of time where a store makes
/// its access in its second cycle: the IVCE window of 12.5.1 by OUT and STS, read by IN and LDS; Figure 13-1's PCIF by
/// an OUT and an STS to an output pin; the low level of 13.2.1 against the end of the instruction; the deep sleep
/// wake-up of chapter 13 and Table 10-1.
/// </summary>
[TestFixture]
public class Mega328Audit5InterruptTimingTests
{
    private const int MCUCR = 0x55, SPMCSR = 0x57, EIFR = 0x3C, PCIFR = 0x3B;

    private static ArduinoUnoSimulation Uno()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;   // internal RC, 6 CK from power-down
        uno.SelfProgramming.HighFuse = 0xDF;  // BOOTRST unprogrammed, 256-word boot section at 0x3F00
        uno.Reset();
        return uno;
    }

    private static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    // The write lands at the end of cycle c whichever instruction makes it; a read by IN is in its only cycle, one by
    // LDS in its second. Returns the code that writes r16 to the data address and then reads it into r20 in cycle c + d.
    private static string WriteThenRead(string write, int address, int value, string read, int readAddress, int d)
    {
        var w = write == "OUT" ? $"out 0x{address - 0x20:X2}, r16" : $"sts 0x{address:X2}, r16";
        var r = read == "IN" ? $"in r20, 0x{readAddress - 0x20:X2}" : $"lds r20, 0x{readAddress:X2}";
        var nops = read == "IN" ? d - 1 : d - 2;
        return $"ldi r16, {value}\n{w}\n{Nops(nops)}{r}\nbreak";
    }

    [TestCase("OUT", "IN", 4, 1)] [TestCase("OUT", "IN", 5, 0)]
    [TestCase("OUT", "LDS", 3, 1)] [TestCase("OUT", "LDS", 4, 1)] [TestCase("OUT", "LDS", 5, 0)]
    [TestCase("STS", "IN", 3, 1)] [TestCase("STS", "IN", 4, 1)] [TestCase("STS", "IN", 5, 0)]
    [TestCase("STS", "LDS", 3, 1)] [TestCase("STS", "LDS", 4, 1)] [TestCase("STS", "LDS", 5, 0)]
    public void IvceIsClearedFourCyclesAfterItIsWritten(string write, string read, int d, int ivce)
    {
        // 12.5.1: "IVCE is cleared by hardware four cycles after it is written": set in cycles c + 1 to c + 4
        var uno = Uno();
        uno.WithAsm(WriteThenRead(write, MCUCR, 1, read, MCUCR, d));
        uno.RunToBreak();
        Assert.That(uno.Data[20], Is.EqualTo(ivce), $"IVCE written by {write} in cycle c, read by {read} in cycle c + {d}");
    }

    [TestCase("OUT", "STS", 4, 2)] [TestCase("OUT", "STS", 5, 0)]
    [TestCase("STS", "OUT", 4, 2)] [TestCase("STS", "OUT", 5, 0)]
    [TestCase("STS", "STS", 4, 2)] [TestCase("STS", "STS", 5, 0)]
    public void IvselIsTakenWithinFourCycles(string first, string second, int d, int mcucr)
    {
        // 12.5.1: "Within four cycles, write the desired value to IVSEL while writing a zero to IVCE"
        var uno = Uno();
        var w1 = first == "OUT" ? "out 0x35, r16" : "sts 0x55, r16";
        var w2 = second == "OUT" ? "out 0x35, r17" : "sts 0x55, r17";
        var nops = second == "OUT" ? d - 1 : d - 2;
        uno.WithAsm($"ldi r16, 1\nldi r17, 2\n{w1}\n{Nops(nops)}{w2}\nin r20, 0x35\nbreak");
        uno.RunToBreak();
        Assert.That(uno.Data[20], Is.EqualTo(mcucr), $"IVSEL by {second} in cycle c + {d} after IVCE by {first}");
    }

    [TestCase("OUT")]
    [TestCase("STS")]
    public void InterruptsAreDisabledForFourCyclesFromTheCycleIvceIsSet(string write)
    {
        // 12.5.1: "Interrupts are disabled in the cycle IVCE is set ... If IVSEL is not written, interrupts remain
        // disabled for four cycles". The SPM ready request is pending before the IVCE write, which SEI lets run first:
        // the four instructions of cycles c + 1 to c + 4 run, and the vector is taken after them
        var uno = Uno();
        var w = write == "OUT" ? "out 0x35, r16" : "sts 0x55, r16";
        uno.WithAsm($@"
            jmp main
            .org 0x64
            break
            .org 0x100
        main:
            ldi r16, 1
            ldi r17, 0x80
            clr r21
            out 0x37, r17
            sei
            {w}
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            inc r21
            break");
        uno.RunToBreak();
        Assert.That((uno.Cpu.Pc, uno.Data[21]), Is.EqualTo((0x32u, (byte)4)));
    }

    [TestCase("OUT", "OUT")]
    [TestCase("OUT", "STS")]
    [TestCase("STS", "STS")]
    public void IvselWriteEndsTheHoldAfterTheNextInstruction(string first, string second)
    {
        // 12.5.1: interrupts "remain disabled until after the instruction following the write to IVSEL": written in the
        // cycle after IVCE, the hold ends after one more instruction, before the four cycles are over; IVSEL set, the
        // SPM ready vector is the boot section's 0x3F00 + 0x32
        var uno = Uno();
        var w1 = first == "OUT" ? "out 0x35, r16" : "sts 0x55, r16";
        var w2 = second == "OUT" ? "out 0x35, r18" : "sts 0x55, r18";
        uno.WithAsm($@"
            ldi r16, 1
            ldi r17, 0x80
            ldi r18, 2
            clr r21
            out 0x37, r17
            sei
            {w1}
            {w2}
            inc r21
            inc r21
            inc r21
            inc r21
            break
            .org 0x7E64
            break");
        uno.RunToBreak();
        Assert.That((uno.Cpu.Pc, uno.Data[21]), Is.EqualTo((0x3F32u, (byte)1)));
    }

    [TestCase("OUT", "IN", 3, 0)] [TestCase("OUT", "IN", 4, 1)] [TestCase("OUT", "IN", 5, 1)]
    [TestCase("OUT", "LDS", 3, 0)] [TestCase("OUT", "LDS", 4, 1)] [TestCase("OUT", "LDS", 5, 1)]
    [TestCase("STS", "IN", 3, 0)] [TestCase("STS", "IN", 4, 1)] [TestCase("STS", "IN", 5, 1)]
    [TestCase("STS", "LDS", 3, 0)] [TestCase("STS", "LDS", 4, 1)] [TestCase("STS", "LDS", 5, 1)]
    public void PinChangeFlagTwoClocksAfterPinSync(string write, string read, int d, int pcif)
    {
        // Figure 13-1: a change after clock edge 1 reaches pin_sync at edge 2 and PCIF at edge 4. The write in cycle c
        // moves the output PB0 at the end of c (Figure 14-4: PINx reads it from c + 2), so PCIF0 reads set from c + 4
        var uno = Uno();
        uno.WithAsm($"ldi r16, 1\nout 0x04, r16\nsts 0x6B, r16\n" + WriteThenRead(write, 0x25, 1, read, PCIFR, d));
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 1, Is.EqualTo(pcif), $"PORTB0 written by {write} in cycle c, PCIFR read by {read} in cycle c + {d}");
    }

    [TestCase("OUT", "IN")]
    [TestCase("STS", "LDS")]
    public void Int0EdgeFromAnOutputSetsTheFlagWhereTheWriteLands(string write, string read)
    {
        // 13.2.1 gives no delay for INTF0 ("The value on the INT0 pin is sampled before detecting edges"); the emulator
        // sets it where the write that moves the output PD2 lands, so the first read after the write sees it
        var uno = Uno();
        uno.WithAsm("ldi r16, 0x03\nsts 0x69, r16\nldi r16, 0x04\nout 0x0A, r16\n" + WriteThenRead(write, 0x2B, 4, read, EIFR, read == "IN" ? 1 : 2));
        uno.RunToBreak();
        Assert.That(uno.Data[20] & 1, Is.EqualTo(1));
    }

    // INT0 low level, then a run of LDS: at the BREAK, cycle t starts; the LDS after it runs in t and t + 1
    private static ArduinoUnoSimulation LowLevelAtTheLds()
    {
        var uno = Uno();
        uno.WithAsm(@"
            jmp main
            .org 0x04
            ldi r21, 1
            break
            .org 0x100
        main:
            ldi r16, 0x01
            out 0x1D, r16
            sei
            break
            lds r0, 0x100
            lds r0, 0x100
            lds r0, 0x100
            ldi r22, 1
            break");
        uno.PortD.SetPinValue(2, true);
        uno.RunToBreak();
        uno.Cpu.Pc++;
        return uno;
    }

    [TestCase(0, 1, 0, Description = "13.2.1: a low level gone in the second cycle of the LDS did not last to its completion: no interrupt")]
    [TestCase(1, 2, 0, Description = "13.2.1: a low level that ends at the instant the LDS completes is not seen (the interrupt logic samples at the end of the cycle, where the rising edge dated t + 2 already is)")]
    [TestCase(1, 3, 1, Description = "13.2.1: \"the low level must be held until the completion of the currently executing instruction to generate an interrupt\": held one cycle past the LDS, INT0 is served after it")]
    public void LowLevelHeldToTheEndOfTheInstruction(int lowAt, int highAt, int served)
    {
        var uno = LowLevelAtTheLds();
        var t = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false, t + (ulong)lowAt);
        uno.PortD.SetPinValue(2, true, t + (ulong)highAt);
        uno.RunInstructions(1);
        Assert.That(uno.Cpu.Cycles, Is.GreaterThanOrEqualTo(t + 2), "the LDS has run");
        uno.RunToBreak();
        Assert.That(uno.Data[21], Is.EqualTo(served), "INT0 served");
    }

    [TestCase(2, 0, TestName = "Power-down: a falling edge on INT0 wakes the Uno and is served")]
    [TestCase(3, 1, TestName = "Power-down: a rising edge on INT1 wakes the Uno and is served")]
    public void EdgeOnIntWakesFromPowerDown(int isc, int index)
    {
        // Chapter 13: "Low level interrupts and the edge interrupt on INT2:0 are detected asynchronously. This implies
        // that these interrupts can be used for waking the part also from sleep modes other than Idle mode"; Table 10-1
        // marks "INT1, INT0 and Pin Change" for power-down, the footnote that limited INT1 and INT0 to the level removed
        // in revision B (41.1 item 4)
        var uno = Uno();
        var pin = (byte)(2 + index);
        uno.PortD.SetPinValue(pin, isc == 2);
        uno.WithAsm($@"
            jmp main
            .org 0x04
            ldi r23, 1
            reti
            .org 0x08
            ldi r23, 2
            reti
            .org 0x100
        main:
            ldi r16, {isc << (2 * index)}
            sts 0x69, r16
            ldi r16, {1 << index}
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
            ldi r24, 1
            break");
        uno.RunCycles(200);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "in power-down");
        uno.PortD.SetPinValue(pin, isc != 2);
        uno.RunToBreak(100_000);
        Assert.That((uno.Data[23], uno.Data[24]), Is.EqualTo((index + 1, 1)), "(the vector served, the main line went on)");
    }

    [Test(Description = "13 note and 10.1: a low level on INT0 dated cycle t while in power-down: 6 CK start-up (CKSEL 0010, SUT 10), \"halted for four cycles in addition to the start-up time\", and the four-cycle response: the vector's first instruction starts in cycle t + 14")]
    public void DatedLowLevelWakesAfterTheStartUpAndEightCycles()
    {
        var uno = Uno();
        uno.PortD.SetPinValue(2, true);
        uno.WithAsm(@"
            jmp main
            .org 0x04
            ldi r23, 1
            break
            .org 0x100
        main:
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
            ldi r24, 1
            break");
        uno.RunCycles(100);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "in power-down");
        var t = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, t);
        uno.RunToBreak(100_000);
        Assert.That((uno.Cpu.Pc, uno.Cpu.Cycles - t), Is.EqualTo((3u, 15UL)), "(the INT0 vector's BREAK after its LDI of cycle t + 14)");
    }

    [TestCase(10, 0, Description = "13 note: a low level dated t in power-down and gone at t + 10, before the wake-up completes: the part wakes, no interrupt")]
    [TestCase(11, 1, Description = "13 note: \"the required level must be held long enough for the MCU to complete the wake-up\": held through cycle t + 10 (6 CK and the four halted cycles), INT0 is served")]
    [TestCase(1, 0, Description = "13 note: \"If the level disappears before the end of the Start-up Time, the MCU will still wake up, but no interrupt will be generated\": a one-cycle low dated in power-down wakes the part")]
    public void DatedLowLevelMustLastThroughTheWakeUp(int heldFor, int served)
    {
        var uno = Uno();
        uno.PortD.SetPinValue(2, true);
        uno.WithAsm(@"
            jmp main
            .org 0x04
            ldi r23, 1
            clr r16
            out 0x1D, r16
            reti
            .org 0x100
        main:
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
            ldi r24, 1
            break");
        uno.RunCycles(100);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "in power-down");
        var t = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, t);
        uno.PortD.SetPinValue(2, true, t + (ulong)heldFor);
        uno.RunToBreak(100_000);
        Assert.That((uno.Data[23], uno.Data[24]), Is.EqualTo((served, 1)), "(INT0 served, the main line went on)");
    }
}
