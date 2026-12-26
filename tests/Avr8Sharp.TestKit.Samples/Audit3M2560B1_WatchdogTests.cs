using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Third datasheet audit, ATmega2560 12.4 and 12.5.2: the edges of the two watchdog fixes (only WDR restarts the
/// counter; the WDCE window takes its fourth cycle) in the other modes, in sleep and with WDTON programmed.
/// </summary>
[TestFixture]
public class Audit3M2560B1_WatchdogTests
{
    private const int WDTCSR = 0x60, MCUSR = 0x54;

    [Test(Description = "12.4.2: \"2. Within the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired\": " +
                        "STS, NOP, NOP, NOP, STS lands on the fifth cycle after the WDCE write, outside the window: WDE stays set and " +
                        "WDCE has been cleared by hardware")]
    public void WriteOnTheFifthCycleAfterWdceIsRefused()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            LDI r16, 0x08
            STS 0x60, r16      ; WDE: set without the sequence
            LDI r16, 0x18
            LDI r17, 0x00
            STS 0x60, r16      ; WDCE | WDE
            NOP
            NOP
            NOP
            STS 0x60, r17      ; fifth cycle after the first write
            LDS r20, 0x60
            BREAK");
        mega.RunToBreak();
        Assert.That(mega.Data[20], Is.EqualTo(0x08));
    }

    [Test(Description = "12.4.2: \"it is required that the system uses the WDR - Watchdog Timer Reset - instruction to restart the counter " +
                        "before the time-out value is reached\", in System Reset mode: 10 ms into a 16 ms period the firmware writes " +
                        "WDE | WDIE (Interrupt and System Reset mode, no timed sequence needed) without WDR. The first time-out still comes " +
                        "at 16 ms: at 17 ms WDIF is set (12.5.2: \"The first time-out in the Watchdog Timer will set WDIF\") and no reset has happened")]
    public void SystemResetMode_SettingWdieDoesNotRestartTheCounter()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            CLI
            LDI r16, 0x08
            STS 0x60, r16      ; WDE: System Reset mode, 16 ms
            LDI r24, lo8(40000)
            LDI r25, hi8(40000)
        d1:
            SBIW r24, 1        ; 4 cycles an iteration: 10 ms at 16 MHz
            BRNE d1
            LDI r16, 0x48
            STS 0x60, r16      ; WDE | WDIE, no WDR
            LDI r24, lo8(28000)
            LDI r25, hi8(28000)
        d2:
            SBIW r24, 1        ; 7 ms
            BRNE d2
            LDS r20, 0x60
            LDS r21, 0x54
            BREAK");
        mega.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x80, Is.EqualTo(0x80), "WDIF: the time-out came at 16 ms, not 26 ms");
            Assert.That(mega.Data[21] & 0x08, Is.Zero, "WDRF: the first time-out in Interrupt and System Reset mode does not reset");
        });
    }

    [Test(Description = "12.4.2: \"In Interrupt mode, the WDT gives an interrupt when the timer expires. This interrupt can be used to wake " +
                        "the device from sleep-modes\", with only WDR restarting the counter: a power-down loop that writes WDTCSR = WDIE " +
                        "after every wake-up (1 ms of start-up later) and never executes WDR is woken at 16, 32 and 48 ms: three " +
                        "interrupts in 50 ms")]
    public void PowerDownLoop_RewritingWdtcsrKeepsThePeriod()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            .org 0
            jmp main
            .org 0x30
            inc r20            ; WDT vector
            reti
        main:
            ldi r20, 0
            ldi r16, 0x40
            sts 0x60, r16      ; WDIE: Interrupt mode, 16 ms
            ldi r16, 0x05
            out 0x33, r16      ; SMCR: power-down, SE
            sei
        loop:
            sleep
            ldi r16, 0x40
            sts 0x60, r16      ; WDIE again, no WDR
            rjmp loop");
        mega.RunMilliseconds(50);
        Assert.That(mega.Data[20], Is.EqualTo(3));
    }

    [Test(Description = "12.4.2: \"The Watchdog always on (WDTON) fuse, if programmed, will force the Watchdog Timer to System Reset mode\" " +
                        "and only WDR restarts the counter: firmware that writes WDTCSR every 8 ms and never executes WDR is reset by the " +
                        "16 ms time-out (WDRF set within 20 ms)")]
    public void Wdton_WritesOfWdtcsrDoNotRestartTheCounter()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            CLI
            LDI r16, 0x08
        outer:
            LDI r24, lo8(32000)
            LDI r25, hi8(32000)
        inner:
            SBIW r24, 1        ; 8 ms
            BRNE inner
            STS 0x60, r16
            RJMP outer");
        mega.Data[MCUSR] = 0;
        mega.SelfProgramming.HighFuse &= 0xEF;     // WDTON programmed: the watchdog starts now
        mega.RunMilliseconds(20);
        Assert.That(mega.Data[MCUSR] & 0x08, Is.EqualTo(0x08));
    }

    [Test(Description = "12.4.2: with WDTON programmed \"the System Reset mode bit (WDE) and Interrupt mode bit (WDIE) are locked to 1 and 0 " +
                        "respectively. To further ensure program security, alterations to the Watchdog set-up must follow timed sequences\": " +
                        "the timed sequence still changes WDP; WDE written 0 and WDIE written 1 in it read 1 and 0")]
    public void Wdton_TimedSequenceChangesThePrescalerOnly()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse &= 0xEF;
        mega.WithAsm(@"
            LDI r16, 0x18
            LDI r17, 0x46      ; WDIE | WDP2 | WDP1, WDE 0
            STS 0x60, r16
            STS 0x60, r17
            NOP
            NOP
            NOP
            NOP                ; WDCE has been cleared by hardware
            LDS r20, 0x60
            LDI r17, 0x40
            STS 0x60, r17      ; WDIE alone, no sequence
            LDS r21, 0x60
            BREAK");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x0E), "WDE 1, WDIE 0, WDP 0110");
            Assert.That(mega.Data[21], Is.EqualTo(0x0E), "WDIE stays 0 and the prescaler stays");
        });
    }

    [Test(Description = "12.5.2 WDTCSR: initial value 0 0 0 0 X 0 0 0, WDE = X: at power-on with WDRF clear it reads 0x00, and the watchdog is stopped")]
    public void WdtcsrReadsZeroAtPowerOn()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.ReadData(WDTCSR), Is.Zero);
            Assert.That(mega.Watchdog.Enabled, Is.False);
        });
    }

    [Test(Description = "12.1: \"During reset, all I/O Registers are set to their initial values\": an external reset in Interrupt mode " +
                        "(WDRF clear) leaves WDTCSR at 0 and the watchdog stopped; no interrupt comes 16 ms later")]
    public void ExternalResetStopsTheWatchdogInInterruptMode()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Data[MCUSR] = 0;
        mega.Cpu.WriteData(WDTCSR, 0x40);
        mega.RunMilliseconds(5);
        mega.Reset();
        mega.RunMilliseconds(30);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.ReadData(WDTCSR), Is.Zero);
            Assert.That(mega.Data[MCUSR], Is.EqualTo(0x02), "EXTRF only");
        });
    }

    [TestCase(0x00, 2048)]
    [TestCase(0x01, 4096)]
    [TestCase(0x02, 8192)]
    [TestCase(0x03, 16384)]
    [TestCase(0x04, 32768)]
    [TestCase(0x05, 65536)]
    [TestCase(0x06, 131072)]
    [TestCase(0x07, 262144)]
    [TestCase(0x20, 524288)]
    [TestCase(0x21, 1048576)]
    [Description("Table 12-2 Watchdog Timer Prescale Select: WDP3:0 = 0000 to 1001 give 2K to 1024K cycles of the 128 kHz oscillator " +
                 "(12.4.2: \"The WDT is a timer counting cycles of a separate on-chip 128kHz oscillator\"), 125 CPU cycles each at 16 MHz: " +
                 "Interrupt mode sets WDIF at that count and not before")]
    public void TimeOutOfEachPrescaler(int wdp, int oscillatorCycles)
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(WDTCSR, 0x18);   // WDCE | WDE: the watchdog starts, and WDP may change
        var start = mega.Cpu.Cycles;
        mega.Cpu.WriteData(WDTCSR, (byte)(0x40 | wdp));
        var timeout = (long)oscillatorCycles * 125;
        mega.RunCycles(timeout - 8);
        var before = mega.Cpu.ReadData(WDTCSR) & 0x80;
        mega.RunCycles(16);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero);
            Assert.That(mega.Cpu.ReadData(WDTCSR) & 0x80, Is.EqualTo(0x80));
            Assert.That(mega.Cpu.Cycles - start, Is.GreaterThanOrEqualTo((ulong)timeout));
        });
    }

    [Test(Description = "Table 12-2: the reserved WDP3:0 = 1010 to 1111 select no time-out the table gives; the emulator doubles on " +
                        "(2048 << WDP), docs/peripherals/power.md, Watchdog. Pinned: WDP = 1010 has not timed out at 8.5 s")]
    public void ReservedPrescalerGoesOnDoubling()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.WriteData(WDTCSR, 0x18);
        mega.Cpu.WriteData(WDTCSR, 0x62);   // WDIE | WDP3 | WDP1: 1010, WDE 0
        mega.RunMilliseconds(8500);
        Assert.That(mega.Cpu.ReadData(WDTCSR) & 0x80, Is.Zero);
    }
}
