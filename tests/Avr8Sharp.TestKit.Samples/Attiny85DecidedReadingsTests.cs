using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny25/45/85 (Atmel-2586Q): statements an earlier audit took as open, which the datasheet decides: EECR's mode and enable bits
/// at power-on and through a reset (5.5.4), the sleep clamp in ADC noise reduction and with INT0 enabled (10.2.5, 7.4.6), ADC0 on the
/// RESET pin (10.3.1) and a second load of a page buffer address (19.2). Run by firmware on the preset.
/// </summary>
[TestFixture]
public class Attiny85DecidedReadingsTests
{
    // PCINT0 and PCINT2 in PCMSK, PCIE clear, INT0 enabled on a falling edge; sleep in the mode given
    private static ATtiny85Simulation PulseFirmware(int mcucr)
    {
        var sim = new ATtiny85Simulation();
        sim.PortB.SetPinValue(0, false);
        sim.PortB.SetPinValue(2, true);
        sim.WithAsm($@"
            rjmp main
            reti
        .org 0x20
        main:
            ldi r16, 0x05
            out 0x15, r16       ; PCMSK: PCINT0, PCINT2
            ldi r16, 0x60
            out 0x3a, r16       ; GIFR: clear INTF0 and PCIF
            ldi r16, 0x40
            out 0x3b, r16       ; GIMSK: INT0 only
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            sei
            sleep
            break");
        sim.RunCycles(200);
        Assert.That(sim.Cpu.IsSleeping, Is.True, "asleep");
        return sim;
    }

    [Test]
    [Description("10.2.5: SLEEP \"is set by the MCU Sleep Controller in Power-down mode\"; 7.4.6: \"In sleep modes where both the I/O clock " +
                 "(clkI/O) and the ADC clock (clkADC) are stopped, the input buffers of the device will be disabled\": ADC noise reduction runs " +
                 "clkADC, so PB0's input is not clamped and a pulse sets PCIF (9.2: pin changes are detected asynchronously) with PCIE clear")]
    public void Adc_Noise_Reduction_Does_Not_Clamp_The_Inputs()
    {
        var sim = PulseFirmware(0x2A);                     // SE, ADC noise reduction, ISC0 = 10
        sim.PortB.SetPinValue(0, true);
        sim.RunCycles(10);
        sim.PortB.SetPinValue(0, false);
        sim.RunCycles(10);
        Assert.That(sim.Cpu.ReadData(0x5A) & 0x20, Is.EqualTo(0x20));
    }

    [Test]
    [Description("10.2.5: \"SLEEP is overridden for port pins enabled as external interrupt pins. If the External Interrupt Request is not " +
                 "enabled, SLEEP is active also for these pins\": in power-down an enabled INT0 (falling edge) keeps PB2's input, so a pulse on " +
                 "PB2 sets PCIF though PCIE is clear, while PB0 (PCINT0, nothing keeping it) is clamped and its pulse sets nothing")]
    public void Enabled_Int0_Keeps_Pb2_In_Power_Down_And_Pb0_Stays_Clamped()
    {
        var sim = PulseFirmware(0x32);                     // SE, power-down, ISC0 = 10
        sim.PortB.SetPinValue(0, true);
        sim.RunCycles(10);
        sim.PortB.SetPinValue(0, false);
        sim.RunCycles(10);
        var afterPb0 = sim.Cpu.ReadData(0x5A) & 0x20;
        sim.PortB.SetPinValue(2, false);
        sim.RunCycles(10);
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(10);
        Assert.That((afterPb0, sim.Cpu.ReadData(0x5A) & 0x20), Is.EqualTo((0, 0x20)));
    }

    [Test]
    [Description("10.3.1 PB5: \"RESET: ... Pullup is activated and output driver and digital input are deactivated when the pin is used as " +
                 "the RESET pin\"; \"ADC0: Analog to Digital Converter, Channel 0\"; Table 10-4 PB5 AIO \"RESET Input, ADC0 Input\": with " +
                 "RSTDISBL unprogrammed the analog input of PB5 still converts (Vcc reference, 2.5 V of 5 V reads 512)")]
    public void Adc0_Converts_While_Pb5_Is_The_Reset_Pin()
    {
        var sim = new ATtiny85Simulation();
        sim.Adc.ChannelValues[0] = 2.5;
        sim.WithAsm(@"
            ldi r16, 0x00
            out 0x07, r16       ; ADMUX: Vcc, ADC0
            ldi r16, 0xC7
            out 0x06, r16       ; ADCSRA: ADEN, ADSC, /128
        wait:
            sbic 0x06, 6
            rjmp wait
            in r20, 0x04
            in r21, 0x05
            break");
        sim.RunToBreak(200_000);
        Assert.That(sim.Cpu.ReadData(20) | sim.Cpu.ReadData(21) << 8, Is.EqualTo(512));
    }

    [Test]
    [Description("5.5.4 EECR, initial value of EEPM1:0 and EEPE given as X: \"During reset, the EEPMn bits will be reset to 0b00 unless the " +
                 "EEPROM is busy programming\"; EEPE \"remains set until the write operation completes\" (5.3.5) and a reset does not stop a " +
                 "write (5.3.6): at power-on EECR reads 0, a reset with no write in progress clears EEPM, a reset during a write keeps EEPM and EEPE")]
    public void Eecr_Mode_And_Enable_Bits_At_Power_On_And_Through_A_Reset()
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.LowFuse = 0xC2;                  // SUT 00: the reset hold is 14CK, the write outlasts it
        var atPowerOn = sim.Cpu.ReadData(0x3C);
        sim.WithAsm(@"
            ldi r16, 0x10
            out 0x1c, r16       ; EEPM 01, no write
            break
            ldi r16, 0x24
            ldi r17, 0x22
            out 0x1c, r16       ; EEPM 10, EEMPE
            out 0x1c, r17       ; EEPE: write only, 1.8 ms
            break
        loop:
            rjmp loop");
        sim.RunToBreak();
        var idle = sim.Cpu.ReadData(0x3C);
        sim.Reset();
        var afterIdleReset = sim.Cpu.ReadData(0x3C);
        // the program runs again from the reset vector: past the first BREAK to the second
        sim.RunToBreak();
        sim.Cpu.Pc++;
        sim.RunToBreak();
        var busy = sim.Cpu.ReadData(0x3C);
        sim.Reset();
        var afterBusyReset = sim.Cpu.ReadData(0x3C);
        sim.RunMilliseconds(3);
        var afterTheWrite = sim.Cpu.ReadData(0x3C);
        Assert.That((atPowerOn, idle, afterIdleReset, busy & 0x32, afterBusyReset & 0x32, afterTheWrite & 0x32),
            Is.EqualTo(((byte)0, (byte)0x10, (byte)0, 0x22, 0x22, 0x20)));
    }
    [Test]
    [Description("19.2: \"Note that it is not possible to write more than one time to each address without erasing the temporary buffer\": a " +
                 "second page load of the same address does not take, and the page write programs the first word")]
    public void Second_Load_Of_An_Address_Does_Not_Take()
    {
        var sim = new ATtiny85Simulation();
        sim.SelfProgramming.ExtendedFuse = 0xFE;             // SELFPRGEN
        static string Load(int word) => $"ldi r30, 0x00\nldi r31, 0x10\nldi r16, 0x{word & 0xFF:X2}\nmov r0, r16\nldi r16, 0x{word >> 8:X2}\nmov r1, r16\nldi r17, 0x01\nout 0x37, r17\nspm\n";
        sim.WithAsm(Load(0x1234) + Load(0x00AA) + "ldi r17, 0x03\nout 0x37, r17\nspm\nldi r17, 0x05\nout 0x37, r17\nspm\nbreak");
        sim.RunToBreak();
        Assert.That(sim.Cpu.ProgramMemory[0x800], Is.EqualTo((ushort)0x1234));
    }
}
