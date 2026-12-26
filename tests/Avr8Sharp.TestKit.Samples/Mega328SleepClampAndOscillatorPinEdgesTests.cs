using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapters 13 and 14, fourth audit pass: the digital input enable of each pin across the six
/// sleep modes on the Uno preset, DIDR against the other terms of a pin's row, the level wake-up from power-down, and the
/// oscillator pins with AS2 set while the system clock is a crystal or an external clock (Table 14-4).
/// </summary>
[TestFixture]
public class Mega328SleepClampAndOscillatorPinEdgesTests
{
    private const int PINB = 0x23, PINC = 0x26, PIND = 0x29, PCIFR = 0x3B, EIFR = 0x3C;
    private const int PCICR = 0x68, PCMSK1 = 0x6C, PCMSK2 = 0x6D, DIDR0 = 0x7E, DIDR1 = 0x7F;

    private static void W(ArduinoUnoSimulation uno, int address, int value) => uno.Cpu.WriteData((ushort)address, (byte)value);

    // Every vector returns; the watchdog interrupt (16 ms) wakes the chip. Before the sleep: PCMSK2, PCICR, EICRA, EIMSK,
    // DIDR0 and PCMSK1 written, PCIFR and EIFR cleared. After it: PCIFR in r20, EIFR in r21, r22 = 1 from the PCINT1 vector.
    private static string Firmware(int smcr, int eicra = 0, int eimsk = 0, int pcmsk2 = 0, int pcicr = 0, int didr0 = 0, int pcmsk1 = 0, bool watchdog = true) => $@"
            jmp main
            .org 0x08
            reti
            .org 0x10
            ldi r22, 1
            reti
            .org 0x18
            reti
            .org 0x100
        main:
            ldi r16, {pcmsk2}
            sts 0x6D, r16
            ldi r16, {pcmsk1}
            sts 0x6C, r16
            ldi r16, {didr0}
            sts 0x7E, r16
            ldi r16, {pcicr}
            sts 0x68, r16
            ldi r16, {eicra}
            sts 0x69, r16
            ldi r16, 0x07
            out 0x1B, r16
            ldi r16, 0x03
            out 0x1C, r16
            ldi r16, {eimsk}
            out 0x1D, r16
            ldi r16, {(watchdog ? 0x40 : 0)}
            sts 0x60, r16
            ldi r16, {smcr}
            out 0x33, r16
            sei
            sleep
            in r20, 0x1B
            in r21, 0x1C
            break
        ";

    // 14.2.5: "If a logic high level ("one") is present on an asynchronous external interrupt pin configured as "Interrupt
    // on Rising Edge, Falling Edge, or Any Logic Change on Pin" while the external interrupt is not enabled, the
    // corresponding External Interrupt Flag will be set when resuming from the above mentioned Sleep mode, as the clamping
    // in these sleep mode produces the requested logic change"; the modes are power-down, power-save, standby and (10.8,
    // 10.10.6, the reading of 9aafaf4) extended standby. Idle and ADC noise reduction keep clkI/O or clkADC: no clamp.
    [TestCase(0x01, 0x03, 0, TestName = "Uno idle: a high masked INT0 (rising) sets no INTF0 on waking")]
    [TestCase(0x03, 0x03, 0, TestName = "Uno ADC noise reduction: a high masked INT0 (rising) sets no INTF0 on waking")]
    [TestCase(0x05, 0x03, 1, TestName = "Uno power-down: a high masked INT0 (rising) sets INTF0 on waking")]
    [TestCase(0x07, 0x02, 1, TestName = "Uno power-save: a high masked INT0 (falling) sets INTF0 on waking")]
    [TestCase(0x0D, 0x01, 1, TestName = "Uno standby: a high masked INT0 (any change) sets INTF0 on waking")]
    [TestCase(0x0F, 0x03, 1, TestName = "Uno extended standby: a high masked INT0 (rising) sets INTF0 on waking")]
    public void HighMaskedInt0SetsItsFlagOnResuming(int smcr, int eicra, int intf0)
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, true);
        uno.WithAsm(Firmware(smcr, eicra: eicra));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        uno.RunToBreak(2_000_000);
        Assert.That(uno.Data[21] & 1, Is.EqualTo(intf0), "INTF0 after the watchdog wake-up");
    }

    // 14.2.5 and Table 14-11 PD2, DIEOE = INT0 ENABLE + PCINT18 • PCIE2 (PCIE2 clear here, INT0 masked): the input is
    // clamped in the four deep modes, so a pulse while asleep reaches no pin change logic; in idle and ADC noise
    // reduction it does (13.2.5, PCIF2 set with PCIE2 clear)
    [TestCase(0x01, 4, TestName = "Uno idle: a pulse on PD2 with PCIE2 clear sets PCIF2")]
    [TestCase(0x03, 4, TestName = "Uno ADC noise reduction: a pulse on PD2 with PCIE2 clear sets PCIF2")]
    [TestCase(0x05, 0, TestName = "Uno power-down: a pulse on clamped PD2 sets no PCIF2")]
    [TestCase(0x07, 0, TestName = "Uno power-save: a pulse on clamped PD2 sets no PCIF2")]
    [TestCase(0x0D, 0, TestName = "Uno standby: a pulse on clamped PD2 sets no PCIF2")]
    public void PulseOnAClampedPinIsNotSeen(int smcr, int pcif2)
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, false);
        uno.WithAsm(Firmware(smcr, pcmsk2: 0x04));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        uno.PortD.SetPinValue(2, true);
        uno.RunCycles(10);
        uno.PortD.SetPinValue(2, false);
        uno.RunToBreak(2_000_000);
        Assert.That(uno.Data[20] & 4, Is.EqualTo(pcif2), "PCIF2");
    }

    [Test(Description = "Table 14-8 PC0: DIEOE = PCINT8 • PCIE1 + ADC0D, DIEOV = PCINT8 • PCIE1: with ADC0D set and the pin change interrupt enabled the input stays on in power-down, and a change on PC0 wakes the chip from the PCINT1 vector")]
    public void DidrPinWithItsPinChangeEnabledWakesFromPowerDown()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortC.SetPinValue(0, false);
        uno.WithAsm(Firmware(0x05, didr0: 0x01, pcmsk1: 0x01, pcicr: 0x02, watchdog: false));
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        uno.PortC.SetPinValue(0, true);
        uno.RunToBreak(2_000_000);
        Assert.That(uno.Data[22], Is.EqualTo(1), "the PCINT1 vector ran");
    }

    [Test(Description = "Table 14-8 PC0 awake: the input follows DIEOV = PCINT8 • PCIE1 under ADC0D whichever of PCICR and PCMSK1 is written last, and goes off again when either term is cleared")]
    public void DidrYieldsToThePinChangeTermWhicheverRegisterIsWrittenLast()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortC.SetPinValue(0, true);
        W(uno, DIDR0, 0x01);
        W(uno, PCICR, 0x02);
        uno.RunCycles(2);
        Assert.That(uno.Data[PINC] & 1, Is.Zero, "ADC0D, PCIE1, PCINT8 clear");
        W(uno, PCMSK1, 0x01);
        uno.RunCycles(2);
        Assert.That(uno.Data[PINC] & 1, Is.EqualTo(1), "PCMSK1 written last");
        W(uno, PCMSK1, 0x00);
        uno.RunCycles(2);
        Assert.That(uno.Data[PINC] & 1, Is.Zero, "PCINT8 cleared");
        W(uno, PCMSK1, 0x01);
        W(uno, PCICR, 0x00);
        uno.RunCycles(2);
        Assert.That(uno.Data[PINC] & 1, Is.Zero, "PCIE1 cleared");
    }

    [Test(Description = "Table 14-10 PD7: DIEOE = PCINT23 • PCIE2, DIEOV = 1 (no AIN1D term); DIDR1 (23.3.2) disables the input alone, and the enabled pin change interrupt keeps it")]
    public void Pd7WithAin1dAndItsPinChangeEnabledReadsThePin()
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(7, true);
        W(uno, DIDR1, 0x02);
        uno.RunCycles(2);
        Assert.That(uno.Data[PIND] & 0x80, Is.Zero, "AIN1D alone");
        W(uno, PCMSK2, 0x80);
        W(uno, PCICR, 0x04);
        uno.RunCycles(2);
        Assert.That(uno.Data[PIND] & 0x80, Is.EqualTo(0x80), "with PCINT23 and PCIE2");
    }

    // Chapter 13 note and 10.5: "If the level disappears before the end of the Start-up Time, the MCU will still wake up,
    // but no interrupt will be generated"; the Uno's low-power crystal (low fuse 0xFF) starts in 16K CK from power-down
    [TestCase(true, TestName = "Uno: an INT0 low level held through the 16K CK start-up is served")]
    [TestCase(false, TestName = "Uno: an INT0 low level gone during the start-up wakes the chip with no interrupt")]
    public void LowLevelWakeUpFromPowerDown(bool held)
    {
        var uno = new ArduinoUnoSimulation();
        uno.PortD.SetPinValue(2, true);
        uno.WithAsm($@"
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
        uno.RunCycles(300);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        uno.PortD.SetPinValue(2, false);
        uno.RunCycles(1000);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "still starting up");
        if (!held) uno.PortD.SetPinValue(2, true);
        uno.RunToBreak(2_000_000);
        Assert.That((uno.Data[23], uno.Data[24]), Is.EqualTo((held ? 1 : 0, 1)), "(INT0 served, the main line went on)");
    }

    // Writes ASSR, then 0xFF to DDRB and PORTB, and reads DDRB, PORTB and PINB back
    private static (int Ddr, int Port, int Pin) Assr(ArduinoUnoSimulation uno, int assr)
    {
        uno.Cpu.Pc = 0;
        uno.WithAsm($@"
            ldi r16, {assr}
            sts 0xB6, r16
            ldi r16, 0xFF
            out 0x04, r16
            out 0x05, r16
            nop
            in r17, 0x04
            in r18, 0x05
            in r19, 0x03
            break");
        uno.RunToBreak();
        return (uno.Data[17], uno.Data[18], uno.Data[19]);
    }

    [Test(Description = "Table 14-4 with a crystal (INTRC 0, EXTCK 0): PB7 PUOE/DDOE = !INTRC • !EXTCK + AS2 and DIEOV = (INTRC + EXTCK) • !AS2, PB6 PUOE/DDOE = !INTRC + AS2 and DIEOV = INTRC • !AS2: both pins are the oscillator's whatever AS2 and EXCLK say")]
    public void CrystalKeepsBothPinsWhateverAs2Says()
    {
        var uno = new ArduinoUnoSimulation();
        Assert.That(uno.SelfProgramming.LowFuse, Is.EqualTo(0xFF), "the Uno's low-power crystal");
        uno.PortB.SetPinValue(6, true);
        uno.PortB.SetPinValue(7, true);
        foreach (var assr in new[] { 0x00, 0x20, 0x60, 0x40, 0x00 })
            Assert.That(Assr(uno, assr), Is.EqualTo((0x3F, 0x3F, 0x3F)), $"ASSR 0x{assr:X2}");
    }

    [Test(Description = "Table 14-4 with an external clock (EXTCK 1): PB6 is the clock input whatever AS2 says; PB7 is free without AS2 and taken by AS2 with EXCLK clear (14.3.1, \"When the AS2 bit in ASSR is set (one) and the EXCLK bit is cleared (zero)\")")]
    public void ExternalClockKeepsPb6AndAs2TakesPb7()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE0;
        uno.Reset();
        Assert.That(Assr(uno, 0x00), Is.EqualTo((0xBF, 0xBF, 0xBF)), "no AS2");
        Assert.That(Assr(uno, 0x20), Is.EqualTo((0x3F, 0x3F, 0x3F)), "AS2");
        Assert.That(Assr(uno, 0x00), Is.EqualTo((0xBF, 0xBF, 0xBF)), "AS2 cleared");
    }
}
