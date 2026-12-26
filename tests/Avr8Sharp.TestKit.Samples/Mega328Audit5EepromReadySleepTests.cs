using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B), the EEPROM ready interrupt against every sleep mode of Table 10-1, by firmware on the Uno preset.
/// The firmware starts an atomic EEPROM write, sets EERIE and sleeps. Table 10-1 gives "SPM/EEPROM Ready" as a wake-up source of
/// idle and ADC noise reduction only (and 10.4 lists "an SPM/EEPROM ready interrupt" among the ADC noise reduction sources); in
/// the other four modes the request waits for a wake-up by INT0, and 7.7 serves it after "one more instruction" of the main
/// program once INT0's routine returns.
/// </summary>
[TestFixture]
public class Mega328Audit5EepromReadySleepTests
{
    private const int EeReadyVector = 0x2C, Int0Vector = 0x02;

    private sealed record Run(ArduinoUnoSimulation Uno, ulong EepeCleared, List<(int Vector, ulong Cycle)> Taken);

    // Starts the write, sleeps in the mode given, and steps cycle by cycle until EEPE reads zero; then runs 1 ms on
    private static Run StartWriteAndSleep(int smcr)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            rjmp main
.org 0x04
            out 0x1D, r1        ; INT0 off
            reti
.org 0x58
            in r20, 0x1F        ; EECR as the routine finds it
            mov r24, r23        ; main instructions run since the sleep
            cbi 0x1F, 3         ; EERIE off, or the constant request comes back
            reti
.org 0x100
main:       clr r1
            ldi r24, 0xFF
            ldi r16, 7
            out 0x21, r16       ; EEARL
            ldi r16, 0x42
            out 0x20, r16       ; EEDR
            ldi r16, 0x01
            out 0x1D, r16       ; INT0, low level; PD2 is held high
            ldi r16, {smcr}
            out 0x33, r16       ; SMCR
            sbi 0x1F, 2         ; EEMPE
            sbi 0x1F, 1         ; EEPE: an atomic write, 3.4 ms
            sbi 0x1F, 3         ; EERIE
            sei
            sleep
            inc r23
            inc r23
loop:       rjmp loop");
        var taken = new List<(int, ulong)>();
        // Raised as the response begins: the vector is reached four cycles later (7.7.1)
        uno.Cpu.OnInterruptDispatch += (address, _) => taken.Add((address, uno.Cpu.Cycles + 4));
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(3);
        Assert.That(uno.Data[0x3F] & 0x02, Is.EqualTo(0x02), "EEPE: the write is in progress at 3 ms");
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep during the write");
        Assert.That(taken, Is.Empty, "no EE READY during the write (8.6.3)");
        for (var i = 0; i < 20_000 && (uno.Data[0x3F] & 0x02) != 0; i++) uno.RunCycles(1);
        Assert.That(uno.Data[0x3F] & 0x02, Is.Zero, "EEPE cleared by hardware");
        var cleared = uno.Cpu.Cycles;
        uno.RunMilliseconds(1);
        return new Run(uno, cleared, taken);
    }

    [TestCase(0x01, TestName = "Idle: EE READY wakes the CPU, the vector four cycles of halt and four of response after EEPE clears")]
    [TestCase(0x03, TestName = "ADC noise reduction: EE READY wakes the CPU, the vector four cycles of halt and four of response after EEPE clears")]
    [Description("Table 10-1: \"SPM/EEPROM Ready\" is a wake-up source in idle and ADC noise reduction; 10.4: \"only ... an SPM/EEPROM " +
                 "ready interrupt ... can wake up the MCU from ADC Noise Reduction mode\"; 8.6.3 EERIE: \"The EEPROM Ready interrupt " +
                 "generates a constant interrupt when EEPE is cleared\"; 10.1 \"The MCU is then halted for four cycles in addition to the " +
                 "start-up time, executes the interrupt routine\" (no start-up time: the clock runs in both modes); 7.7.1: four cycles of " +
                 "response. The write completes during the sleep, and the routine runs before any instruction after SLEEP")]
    public void WakingModes_EeReadyWakesTheCpu(int smcr)
    {
        var run = StartWriteAndSleep(smcr);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken.Select(t => t.Vector), Is.EqualTo(new[] { EeReadyVector }), "EE READY alone, once (the routine clears EERIE)");
            Assert.That((long)(run.Taken[0].Cycle - run.EepeCleared), Is.EqualTo(4 + 4), "4 of halt, 4 of response");
            Assert.That(run.Uno.Data[24], Is.Zero, "no instruction after SLEEP ran before the routine");
            Assert.That(run.Uno.Data[20] & 0x0A, Is.EqualTo(0x08), "EECR in the routine: EERIE, EEPE clear");
            Assert.That(run.Uno.Eeprom.Backend.ReadMemory(7), Is.EqualTo(0x42), "the byte is programmed");
            Assert.That(run.Uno.Cpu.IsSleeping, Is.False, "awake");
        });
    }

    [TestCase(0x05, TestName = "Power-down: EE READY does not wake; served after INT0, one main instruction after its RETI")]
    [TestCase(0x07, TestName = "Power-save: EE READY does not wake; served after INT0, one main instruction after its RETI")]
    [TestCase(0x0D, TestName = "Standby: EE READY does not wake; served after INT0, one main instruction after its RETI")]
    [TestCase(0x0F, TestName = "Extended standby: EE READY does not wake; served after INT0, one main instruction after its RETI")]
    [Description("Table 10-1: \"SPM/EEPROM Ready\" is no wake-up source in power-down, power-save, standby and extended standby (10.5: " +
                 "\"Only an External Reset, a Watchdog System Reset, a Watchdog Interrupt, a Brown-out Reset, a 2-wire Serial Interface " +
                 "address match, an external level interrupt on INT0 or INT1, or a pin change interrupt can wake up the MCU\"; 10.6 to 10.8 " +
                 "identical to power-down or power-save but for Timer/Counter2 and the oscillator). The request waits; INT0, of higher " +
                 "priority (7.7 \"The lower the address the higher is the priority level\"), wakes the CPU and is served first; 7.7 \"When " +
                 "the AVR exits from an interrupt, it will always return to the main program and execute one more instruction before any " +
                 "pending interrupt is served\"; 7.7.1: RETI four cycles, response four cycles. INT0 vector V: OUT (1), RETI (4), INC (1), " +
                 "response (4): EE READY's vector at V + 10")]
    public void NonWakingModes_EeReadyWaitsForAnotherWakeUp(int smcr)
    {
        var run = StartWriteAndSleep(smcr);
        var uno = run.Uno;
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken, Is.Empty, "EE READY does not wake the CPU");
            Assert.That(uno.Cpu.IsSleeping, Is.True, "still asleep 1 ms after EEPE cleared");
            Assert.That(uno.Data[0x3F] & 0x0A, Is.EqualTo(0x08), "EERIE set, EEPE clear");
            Assert.That(uno.Eeprom.Backend.ReadMemory(7), Is.EqualTo(0x42), "the byte is programmed during the sleep");
        });

        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(2);
        Assert.Multiple(() =>
        {
            Assert.That(run.Taken.Select(t => t.Vector), Is.EqualTo(new[] { Int0Vector, EeReadyVector }), "INT0 wakes, then EE READY");
            Assert.That((long)(run.Taken[1].Cycle - run.Taken[0].Cycle), Is.EqualTo(1 + 4 + 1 + 4), "OUT, RETI, one main instruction, response");
            Assert.That(uno.Data[24], Is.EqualTo(1), "exactly one instruction after SLEEP ran before EE READY");
            Assert.That(uno.Data[20] & 0x0A, Is.EqualTo(0x08), "EECR in the routine: EERIE, EEPE clear");
        });
    }
}
