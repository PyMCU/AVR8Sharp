using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B), by firmware on the Uno preset (fuses low 0xFF, high 0xDF: a 256-word boot section at word
/// 0x3F00, the crystal's 16K CK start-up from power-down and power-save, six cycles from standby).
/// Part one: a boot loader starts an SPM operation with SPMIE set and sleeps in each mode of Table 10-1. Its vectors are
/// in the boot section (IVSEL), as 27.8.4 asks. Table 10-1 gives "SPM/EEPROM Ready" as a wake-up source of idle and ADC
/// noise reduction only. A page operation on the RWW section is still running when SLEEP executes. One on the NRWW
/// section halts the CPU (27.4), so SLEEP comes after it, with SPMEN already clear. The same holds after RWWSRE, which
/// clears SPMEN when its SPM completes.
/// Part two: EE READY in standby and extended standby at the absolute cycle of an INT0 wake-up dated ahead.
/// </summary>
[TestFixture]
public class Mega328Audit5SleepSpmAndEeReadyTests
{
    private const int SpmReadyVector = 0x32, EeReadyVector = 0x2C, Int0Vector = 0x02;
    private const uint SleepWord = 0x3F81;
    private const ushort Loaded = 0xA5C3;

    public enum Target { RwwErase, RwwWrite, RwwsRe, NrwwErase, NrwwWrite }

    private static bool Waking(int smcr) => smcr is 0x01 or 0x03;

    private static ulong StartUp(int smcr) => smcr switch
    {
        0x05 or 0x07 => 16384,    // 10.5, 10.6: the CKSEL start-up of the low power crystal, 16K CK
        0x0D or 0x0F => 6,        // 10.7, 10.8: "the device wakes up in six clock cycles"
        _ => 0,
    };

    private static uint PageWord(Target t) => t is Target.NrwwErase or Target.NrwwWrite ? 0x3800u : 0x80u;

    private static string Operation(Target t)
    {
        var z = PageWord(t) * 2;
        var setZ = $"ldi r30, 0x{z & 0xFF:X2}\n ldi r31, 0x{z >> 8:X2}\n";
        const string load = "ldi r16, 0xC3\n mov r0, r16\n ldi r16, 0xA5\n mov r1, r16\n ldi r16, 0x01\n out 0x37, r16\n spm\n";
        return t switch
        {
            Target.RwwErase or Target.NrwwErase => setZ + "ldi r16, 0x83\n out 0x37, r16\n spm\n",
            Target.RwwWrite or Target.NrwwWrite => setZ + load + "ldi r16, 0x85\n out 0x37, r16\n spm\n",
            // An erase of the RWW section polled to its end with SPMIE clear, then RWWSRE with SPMIE
            _ => setZ + "ldi r16, 0x03\n out 0x37, r16\n spm\n poll: in r16, 0x37\n sbrc r16, 0\n rjmp poll\n" +
                 "ldi r16, 0x91\n out 0x37, r16\n spm\n",
        };
    }

    private static string Firmware(Target t, int smcr) => $@"
            jmp boot
.org 0x7E04
            out 0x1D, r2        ; INT0 off
            reti
.org 0x7E64
            in r20, 0x37        ; SPMCSR as the routine finds it
            mov r24, r23        ; instructions after SLEEP run before the routine
            out 0x37, r2        ; SPMIE off, or the constant request comes back
            reti
.org 0x7E80
boot:       clr r2
            ldi r24, 0xFF
            ldi r16, 0x01
            ldi r17, 0x02
            out 0x35, r16       ; IVCE
            out 0x35, r17       ; IVSEL: the vectors in the boot section
            ldi r16, 0x01
            out 0x1D, r16       ; INT0, low level; PD2 is held high
            ldi r16, 0x{smcr:X2}
            out 0x33, r16       ; SMCR
            {Operation(t)}
            rjmp tail
.org 0x7F00
tail:       sei
            sleep               ; word 0x3F81
            inc r23
            inc r23
            in r21, 0x37        ; SPMCSR before RWWSRE
            ldi r16, 0x11
            out 0x37, r16
            spm                 ; RWWSRE
            in r22, 0x37        ; SPMCSR after it
loop:       rjmp loop";

    private sealed record Run(ArduinoUnoSimulation Uno, List<(int Vector, ulong Cycle)> Taken);

    private static Run Build(Target t, int smcr)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(Firmware(t, smcr));
        var page = PageWord(t);
        var before = t is Target.RwwWrite or Target.NrwwWrite ? (ushort)0xFFFF : (ushort)0x1234;
        for (var i = 0; i < 64; i++) uno.Cpu.ProgramMemory[page + i] = before;
        var taken = new List<(int, ulong)>();
        // Raised as the response begins: the vector is reached four cycles later (7.7.1)
        uno.Cpu.OnInterruptDispatch += (address, _) => taken.Add((address, uno.Cpu.Cycles + 4));
        uno.PortD.SetPinValue(2, true);
        return new Run(uno, taken);
    }

    private static void AssertFlash(ArduinoUnoSimulation uno, Target t)
    {
        var page = PageWord(t);
        if (t is Target.RwwWrite or Target.NrwwWrite)
        {
            Assert.That(uno.Cpu.ProgramMemory[page], Is.EqualTo(Loaded), "the loaded word is programmed");
            Assert.That(uno.Cpu.ProgramMemory[page + 1], Is.EqualTo(0xFFFF), "a word not loaded stays erased");
        }
        else
            Assert.That(uno.Cpu.ProgramMemory.Skip((int)page).Take(64), Is.All.EqualTo(0xFFFF), "the page is erased");
    }

    private static ulong SpmcsrClears(ArduinoUnoSimulation uno)
    {
        for (var i = 0; i < 100_000 && (uno.Data[0x57] & 0x01) != 0; i++) uno.RunCycles(1);
        Assert.That(uno.Data[0x57] & 0x01, Is.Zero, "SPMEN cleared by hardware");
        return uno.Cpu.Cycles;
    }

    [Test]
    [Combinatorial]
    [Description("Table 10-1: \"SPM/EEPROM Ready\" wakes from idle and ADC noise reduction; 10.4: \"an SPM/EEPROM ready interrupt\" " +
                 "wakes from ADC noise reduction; 27.4 \"When erasing or writing a page located inside the RWW section, the NRWW section " +
                 "can be read during the operation\"; 27.9.1 SPMEN: \"During Page Erase and Page Write, the SPMEN bit remains high until " +
                 "the operation is completed\"; SPMIE: \"The SPM ready Interrupt will be executed as long as the SPMEN bit in the SPMCSR " +
                 "Register is cleared\"; 10.1 \"halted for four cycles in addition to the start-up time\" (none in these modes); 7.7.1 four " +
                 "cycles of response. RWWSB: \"cleared if the RWWSRE bit is written to one after a Self-Programming operation is completed\". " +
                 "The SPM is started before SLEEP, completes during the sleep, and the vector starts 4 + 4 cycles after SPMEN clears")]
    public void RwwOperationCompletesAsleepAndWakesIdleAndAdc(
        [Values(Target.RwwErase, Target.RwwWrite)] Target target, [Values(0x01, 0x03)] int smcr)
    {
        var run = Build(target, smcr);
        var uno = run.Uno;
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep during the operation");
        Assert.That(uno.Data[0x57] & 0x41, Is.EqualTo(0x41), "SPMEN and RWWSB set during the operation");
        var cleared = SpmcsrClears(uno);
        uno.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken.Select(x => x.Vector), Is.EqualTo(new[] { SpmReadyVector }), "SPM READY alone, once");
            Assert.That((long)(run.Taken[0].Cycle - cleared), Is.EqualTo(4 + 4), "4 of halt, 4 of response");
            Assert.That(uno.Data[24], Is.Zero, "no instruction after SLEEP ran before the routine");
            Assert.That(uno.Data[20], Is.EqualTo(0xC0), "SPMCSR in the routine: SPMIE, RWWSB, SPMEN clear");
            Assert.That(uno.Data[21], Is.EqualTo(0x40), "RWWSB still set after the operation, before RWWSRE");
            Assert.That(uno.Data[22] & 0x41, Is.Zero, "RWWSRE clears RWWSB");
            AssertFlash(uno, target);
        });
    }

    [Test]
    [Combinatorial]
    [Description("Table 10-1: \"SPM/EEPROM Ready\" is no wake-up source in power-down, power-save, standby and extended standby (10.5 " +
                 "lists the sources and leaves it out). The operation started before SLEEP completes asleep (SPMEN clears; written nowhere " +
                 "whether the flash timer runs in these modes: the emulator's reading). INT0's low level dated t wakes the part: start-up " +
                 "(16K CK, 6 CK), \"halted for four cycles\" (10.1), 4 of response: INT0's vector at t + start-up + 8. 7.7: \"execute one " +
                 "more instruction before any pending interrupt is served\": OUT, RETI (4), INC, response (4): SPM READY's vector 10 later")]
    public void RwwOperationCompletesAsleepAndWaitsForInt0(
        [Values(Target.RwwErase, Target.RwwWrite)] Target target, [Values(0x05, 0x07, 0x0D, 0x0F)] int smcr)
    {
        var run = Build(target, smcr);
        var uno = run.Uno;
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep during the operation");
        Assert.That(uno.Data[0x57] & 0x41, Is.EqualTo(0x41), "SPMEN and RWWSB set during the operation");
        uno.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken, Is.Empty, "SPM READY does not wake the CPU");
            Assert.That(uno.Cpu.IsSleeping, Is.True, "still asleep after the operation");
            Assert.That(uno.Data[0x57], Is.EqualTo(0xC0), "SPMIE and RWWSB set, SPMEN clear: the operation completed asleep");
        });
        var t = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, t);
        uno.RunMilliseconds(3);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken.Select(x => x.Vector), Is.EqualTo(new[] { Int0Vector, SpmReadyVector }), "INT0 wakes, then SPM READY");
            Assert.That(run.Taken[0].Cycle - t, Is.EqualTo(StartUp(smcr) + 4 + 4), "INT0's vector: start-up, 4 of halt, 4 of response");
            Assert.That((long)(run.Taken[1].Cycle - run.Taken[0].Cycle), Is.EqualTo(1 + 4 + 1 + 4), "OUT, RETI, one main instruction, response");
            Assert.That(uno.Data[24], Is.EqualTo(1), "exactly one instruction after SLEEP ran before SPM READY");
            Assert.That(uno.Data[20], Is.EqualTo(0xC0), "SPMCSR in the routine: SPMIE, RWWSB, SPMEN clear");
            Assert.That(uno.Data[21], Is.EqualTo(0x40), "RWWSB still set, before RWWSRE");
            Assert.That(uno.Data[22] & 0x41, Is.Zero, "RWWSRE clears RWWSB");
            AssertFlash(uno, target);
        });
    }

    [Test]
    [Combinatorial]
    [Description("27.4 \"When erasing or writing a page located inside the NRWW section, the CPU is halted during the entire operation\"; " +
                 "27.9.1 SPMEN \"will auto-clear upon completion of an SPM instruction\" (RWWSRE); so SLEEP comes with SPMEN clear and SPM " +
                 "READY pending. 7.7 \"The instruction following SEI will be executed before any pending interrupts\": SLEEP runs (1 cycle) " +
                 "and, in idle and ADC noise reduction (Table 10-1), the request wakes the part at once: \"halted for four cycles\" (10.1), " +
                 "4 of response: the vector at SLEEP's cycle + 1 + 4 + 4. RWWSB is set only by an operation on the RWW section (27.9.1)")]
    public void OperationEndedBeforeSleepWakesIdleAndAdcAtOnce(
        [Values(Target.NrwwErase, Target.NrwwWrite, Target.RwwsRe)] Target target, [Values(0x01, 0x03)] int smcr)
    {
        var run = Build(target, smcr);
        var uno = run.Uno;
        uno.RunToWordAddress(SleepWord, 1_000_000);
        var sleepAt = uno.Cpu.Cycles;
        Assert.That(uno.Data[0x57], Is.EqualTo(0x80), "SPMIE set, SPMEN and RWWSB clear when SLEEP starts");
        uno.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken.Select(x => x.Vector), Is.EqualTo(new[] { SpmReadyVector }), "SPM READY alone, once");
            Assert.That(run.Taken[0].Cycle - sleepAt, Is.EqualTo(1 + 4 + 4), "SLEEP, 4 of halt, 4 of response");
            Assert.That(uno.Data[24], Is.Zero, "no instruction after SLEEP ran before the routine");
            Assert.That(uno.Data[20], Is.EqualTo(0x80), "SPMCSR in the routine: SPMIE alone");
            AssertFlash(uno, target == Target.RwwsRe ? Target.RwwErase : target);
        });
    }

    [Test]
    [Combinatorial]
    [Description("As above, in power-down, power-save, standby and extended standby, where Table 10-1 gives no wake-up by SPM/EEPROM " +
                 "Ready: SLEEP with SPM READY pending stays asleep; INT0's low level dated t wakes the part, its vector at t + start-up " +
                 "(16K CK from power-down and power-save, six from standby, 10.5 to 10.8) + 4 (10.1) + 4 (7.7.1), and SPM READY follows " +
                 "one main instruction after its RETI (7.7): 10 cycles after INT0's vector")]
    public void OperationEndedBeforeSleepWaitsForInt0(
        [Values(Target.NrwwErase, Target.NrwwWrite, Target.RwwsRe)] Target target, [Values(0x05, 0x07, 0x0D, 0x0F)] int smcr)
    {
        var run = Build(target, smcr);
        var uno = run.Uno;
        uno.RunToWordAddress(SleepWord, 1_000_000);
        Assert.That(uno.Data[0x57], Is.EqualTo(0x80), "SPMIE set, SPMEN and RWWSB clear when SLEEP starts");
        uno.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken, Is.Empty, "SPM READY does not wake the CPU");
            Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        });
        var t = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, t);
        uno.RunMilliseconds(3);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken.Select(x => x.Vector), Is.EqualTo(new[] { Int0Vector, SpmReadyVector }), "INT0 wakes, then SPM READY");
            Assert.That(run.Taken[0].Cycle - t, Is.EqualTo(StartUp(smcr) + 4 + 4), "INT0's vector: start-up, 4 of halt, 4 of response");
            Assert.That((long)(run.Taken[1].Cycle - run.Taken[0].Cycle), Is.EqualTo(1 + 4 + 1 + 4), "OUT, RETI, one main instruction, response");
            Assert.That(uno.Data[24], Is.EqualTo(1), "exactly one instruction after SLEEP ran before SPM READY");
            Assert.That(uno.Data[20], Is.EqualTo(0x80), "SPMCSR in the routine: SPMIE alone");
            AssertFlash(uno, target == Target.RwwsRe ? Target.RwwErase : target);
        });
    }

    // Part two: the firmware of Mega328Audit5EepromReadySleepTests, with an INT0 level dated ahead
    [TestCase(0x0D, TestName = "Standby: EE READY waits; INT0 dated t at t + 6 + 4 + 4, EE READY one main instruction after its RETI")]
    [TestCase(0x0F, TestName = "Extended standby: EE READY waits; INT0 dated t at t + 6 + 4 + 4, EE READY one main instruction after its RETI")]
    [Description("Table 10-1: \"SPM/EEPROM Ready\" is no wake-up source in standby and extended standby; 10.7 and 10.8 \"From Standby " +
                 "mode, the device wakes up in six clock cycles\" (the Uno's crystal); 10.1 \"halted for four cycles in addition to the " +
                 "start-up time\"; 7.7.1 four cycles of response: INT0's vector at t + 14 for a level dated t. 7.7 \"one more " +
                 "instruction before any pending interrupt is served\": OUT, RETI (4), INC, response (4): EE READY's vector at t + 24")]
    public void EeReadyInStandbyAtTheAbsoluteCycle(int smcr)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            rjmp main
.org 0x04
            out 0x1D, r1
            reti
.org 0x58
            in r20, 0x1F
            mov r24, r23
            cbi 0x1F, 3
            reti
.org 0x100
main:       clr r1
            ldi r24, 0xFF
            ldi r16, 7
            out 0x21, r16
            ldi r16, 0x42
            out 0x20, r16
            ldi r16, 0x01
            out 0x1D, r16
            ldi r16, {smcr}
            out 0x33, r16
            sbi 0x1F, 2
            sbi 0x1F, 1
            sbi 0x1F, 3
            sei
            sleep
            inc r23
            inc r23
loop:       rjmp loop");
        var taken = new List<(int Vector, ulong Cycle)>();
        uno.Cpu.OnInterruptDispatch += (address, _) => taken.Add((address, uno.Cpu.Cycles + 4));
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(taken, Is.Empty, "EE READY does not wake the CPU");
            Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
            Assert.That(uno.Data[0x3F] & 0x0A, Is.EqualTo(0x08), "EERIE set, EEPE clear: the write completed asleep");
        });
        var t = uno.Cpu.Cycles + 5;
        uno.PortD.SetPinValue(2, false, t);
        uno.RunMilliseconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(taken.Select(x => x.Vector), Is.EqualTo(new[] { Int0Vector, EeReadyVector }), "INT0 wakes, then EE READY");
            Assert.That(taken[0].Cycle, Is.EqualTo(t + 6 + 4 + 4), "INT0's vector at t + 14");
            Assert.That(taken[1].Cycle, Is.EqualTo(t + 6 + 4 + 4 + 1 + 4 + 1 + 4), "EE READY's vector at t + 24");
            Assert.That(uno.Data[24], Is.EqualTo(1), "one instruction after SLEEP ran before EE READY");
            Assert.That(uno.Eeprom.Backend.ReadMemory(7), Is.EqualTo(0x42), "the byte is programmed");
        });
    }
}
