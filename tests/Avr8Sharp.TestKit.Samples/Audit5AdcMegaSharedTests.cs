using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit: the statements the ATmega2560's chapter 26 repeats word for word from the ATmega328P's
/// chapter 24, which earlier passes tested on the ATmega328P's configuration only, now on both presets.
/// </summary>
[TestFixture]
public class Audit5AdcMegaSharedTests
{
    const ushort ADCL = 0x78, ADCH = 0x79, ADCSRA = 0x7a, ADCSRB = 0x7b, ADMUX = 0x7c, PRR = 0x64, TIFR0 = 0x35, TCCR0B = 0x45;
    const int ADEN = 0x80, ADSC = 0x40, ADATE = 0x20, ADIF = 0x10, ADIE = 0x08;
    const int Clk2 = 1;           // ADPS = 001, division factor 2
    const int First = 1 + 50;     // a first conversion, from a write by the host: half a clock, then 25
    const int Normal = 2 + 26;    // a normal one: up to one clock, then 13

    private sealed record Chip(AvrTestSimulation Board, Cpu Cpu, AdcPeripheral Adc, GpioPort Int0Port, byte Int0Pin, int AdcVector);

    private static Chip Make(string chip)
    {
        if (chip == "m328")
        {
            var uno = new ArduinoUnoSimulation();
            return new Chip(uno, uno.Cpu, uno.Adc, uno.PortD, 2, 0x54);
        }
        var mega = new ArduinoMegaSimulation();
        return new Chip(mega, mega.Cpu, mega.Adc, mega.PortD, 0, 0x74);
    }

    private static readonly string[] Chips = ["m328", "m2560"];

    private static bool Busy(Chip c) => (c.Cpu.ReadData(ADCSRA) & ADSC) != 0;
    private static bool Done(Chip c) => (c.Cpu.Mmio.Data[ADCSRA] & ADIF) != 0;
    private static int Result(Chip c) => c.Cpu.Mmio.Data[ADCL] | c.Cpu.Mmio.Data[ADCH] << 8;

    private static void Convert(Chip c, int extra = 0)
    {
        c.Cpu.WriteData(ADCSRA, (byte)(ADEN | ADSC | Clk2 | extra));
        c.Board.RunCycles(First + 2);
        Assert.That(Done(c), Is.True, "the conversion ended");
        c.Cpu.WriteData(ADCSRA, (byte)(ADEN | ADIF | Clk2 | extra));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.9 / ATmega2560 26.8: Initial Value 0 of ADMUX, ADCSRA, ADCSRB, ADCL, ADCH, DIDR0 (and DIDR2 on the ATmega2560) after a reset")]
    public void Registers_Reset_To_Zero(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADMUX, 0xc0);
        c.Cpu.WriteData(ADCSRB, 0x07);
        c.Cpu.WriteData(0x7e, 0x3f);
        if (chip == "m2560") c.Cpu.WriteData(0x7d, 0xff);
        c.Adc.ChannelValues[0] = 0.5;
        Convert(c);
        c.Cpu.WriteData(ADCSRA, ADEN | ADATE | ADIE | Clk2);
        Assert.That(Result(c), Is.Not.Zero);
        c.Board.Reset();
        foreach (var address in chip == "m2560" ? new ushort[] { ADMUX, ADCSRA, ADCSRB, ADCL, ADCH, 0x7e, 0x7d } : [ADMUX, ADCSRA, ADCSRB, ADCL, ADCH, 0x7e])
            Assert.That(c.Cpu.ReadData(address), Is.Zero, $"0x{address:x2}");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.4 / ATmega2560 26.4: the prescaler \"is continuously reset when ADEN is low\"; 24.9.2 / 26.8.3 ADSC: \"ADSC will read as one as long as a conversion is in progress\": written with ADEN clear it starts nothing")]
    public void Adsc_Without_Aden_Starts_Nothing(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADCSRA, ADSC | Clk2);
        Assert.That(c.Cpu.ReadData(ADCSRA) & ADSC, Is.Zero);
        c.Board.RunCycles(200);
        Assert.That(Done(c), Is.False);
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.9.2 / ATmega2560 26.8.3 ADSC: \"Writing zero to this bit has no effect\"; ADEN alone starts no conversion")]
    public void Adsc_Zero_Starts_Nothing(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADCSRA, ADEN | Clk2);
        c.Board.RunCycles(200);
        Assert.That((Busy(c), Done(c)), Is.EqualTo((false, false)));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.2 / ATmega2560 26.2: \"Once ADCL is read, ADC access to Data Registers is blocked. This means that if ADCL has been read, and a conversion completes before ADCH is read, neither register is updated and the result from the conversion is lost. When ADCH is read, ADC access to the ADCH and ADCL Registers is re-enabled\"; \"the interrupt will trigger even if the result is lost\"")]
    public void Reading_Adcl_Locks_The_Data_Registers(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADMUX, 0x40);
        c.Adc.ChannelValues[0] = 2.5;
        Convert(c);
        Assert.That(Result(c), Is.EqualTo(512));
        c.Cpu.ReadData(ADCL);
        c.Adc.ChannelValues[0] = 1.25;
        c.Cpu.WriteData(ADCSRA, ADEN | ADSC | Clk2);
        c.Board.RunCycles(Normal + 2);
        Assert.That(Done(c), Is.True, "ADIF set with the result lost");
        Assert.That(Result(c), Is.EqualTo(512));
        c.Cpu.ReadData(ADCH);
        c.Cpu.WriteData(ADCSRA, ADEN | ADIF | ADSC | Clk2);
        c.Board.RunCycles(Normal + 2);
        Assert.That(Result(c), Is.EqualTo(256));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.2, 24.9.3 / ATmega2560 26.2, 26.8.4: \"If the result is left adjusted and no more than 8-bit precision is required, it is sufficient to read ADCH\"")]
    public void Reading_Adch_Alone_Locks_Nothing(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADMUX, 0x60);
        c.Adc.ChannelValues[0] = 2.5;
        Convert(c);
        Assert.That(c.Cpu.ReadData(ADCH), Is.EqualTo(0x80));
        c.Adc.ChannelValues[0] = 1.25;
        c.Cpu.WriteData(ADCSRA, ADEN | ADSC | Clk2);
        c.Board.RunCycles(Normal + 2);
        Assert.That(c.Cpu.ReadData(ADCH), Is.EqualTo(0x40));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.9.2 / ATmega2560 26.8.3 ADEN: \"Turning the ADC off while a conversion is in progress, will terminate this conversion\"")]
    public void Clearing_Aden_Terminates_The_Conversion(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADMUX, 0x40);
        c.Adc.ChannelValues[0] = 2.5;
        c.Cpu.WriteData(ADCSRA, ADEN | ADSC | Clk2);
        c.Board.RunCycles(30);
        c.Cpu.WriteData(ADCSRA, Clk2);
        c.Board.RunCycles(100);
        Assert.That((Done(c), Busy(c), Result(c)), Is.EqualTo((false, false, 0)));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.3 / ATmega2560 26.3: \"If Auto Triggering is enabled, single conversions can be started by writing ADSC in ADCSRA to one\"")]
    public void Adsc_With_Auto_Trigger_Starts_One_Conversion(string chip)
    {
        var c = Make(chip);
        var asked = 0;
        c.Adc.ReadChannelVolts = ch => { asked++; return 0; };
        c.Cpu.WriteData(ADCSRB, 0x04);
        c.Cpu.WriteData(ADCSRA, ADEN | ADSC | ADATE | Clk2);
        Assert.That(Busy(c), Is.True);
        c.Board.RunCycles(200);
        Assert.That((asked, Busy(c)), Is.EqualTo((1, false)));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P Figure 24-2 / ATmega2560 Figure 26-2: the edge detector comes before the ADATE gate; 24.9.2 ADATE: \"The ADC will start a conversion on a positive edge of the selected trigger signal\": ADATE written with the flag already set starts nothing")]
    public void Adate_Written_With_The_Flag_Set_Starts_Nothing(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADCSRA, ADEN | Clk2);
        c.Cpu.WriteData(ADCSRB, 0x04);
        c.Cpu.WriteData(TCCR0B, 0x01);
        c.Board.RunCycles(300);
        Assert.That(c.Cpu.Mmio.Data[TIFR0] & 1, Is.EqualTo(1), "TOV0 set");
        c.Cpu.WriteData(ADCSRA, ADEN | ADATE | Clk2);
        Assert.That(Busy(c), Is.False);
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.9.4 / ATmega2560 26.8.5: \"If ADATE is cleared, the ADTS[2:0] settings will have no effect\"; \"If ADEN in ADCSRA is set, this will start a conversion\"; \"Switching to Free Running mode (ADTS[2:0]=0) will not cause a trigger event, even if the ADC Interrupt Flag is set\"")]
    public void Switching_Sources_That_Start_Nothing(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(TCCR0B, 0x01);
        c.Board.RunCycles(300);
        c.Cpu.WriteData(ADCSRA, ADEN | Clk2);
        c.Cpu.WriteData(ADCSRB, 0x04);
        Assert.That(Busy(c), Is.False, "ADATE clear");
        c.Cpu.WriteData(ADCSRB, 0x02);
        c.Cpu.WriteData(ADCSRA, ADATE | Clk2);
        c.Cpu.WriteData(ADCSRB, 0x04);
        c.Board.RunCycles(100);
        Assert.That((Busy(c), Done(c)), Is.EqualTo((false, false)), "ADEN clear");
        // A conversion with ADIF left set, then ADATE and a switch to free running
        Convert(c);
        c.Cpu.WriteData(ADCSRB, 0x02);
        c.Cpu.WriteData(ADCSRA, ADEN | ADSC | Clk2);
        c.Board.RunCycles(Normal + 2);
        Assert.That(Done(c), Is.True, "ADIF set");
        c.Cpu.WriteData(ADCSRA, ADEN | ADATE | Clk2);
        c.Cpu.WriteData(ADCSRB, 0x00);
        Assert.That(Busy(c), Is.False, "switching to free running with ADIF set");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.3 / ATmega2560 26.3: \"If the trigger signal still is set when the conversion completes, a new conversion will not be started. If another positive edge occurs on the trigger signal during conversion, the edge will be ignored ... the Interrupt Flag must be cleared in order to trigger a new conversion at the next interrupt event\"")]
    public void Trigger_Edges_During_And_After_A_Conversion(string chip)
    {
        var c = Make(chip);
        var asked = 0;
        c.Adc.ReadChannelVolts = ch => { asked++; return 0; };
        c.Cpu.WriteData(ADCSRB, 0x04);
        c.Cpu.WriteData(ADCSRA, ADEN | ADATE | Clk2);
        // TOV0 rises every 256 cycles once Timer0 runs; each conversion here samples within 31 cycles of its trigger
        c.Cpu.WriteData(TCCR0B, 0x01);
        c.Board.RunCycles(300);
        Assert.That(asked, Is.EqualTo(1), "the first rising edge of TOV0");
        c.Board.RunCycles(600);
        Assert.That(asked, Is.EqualTo(1), "TOV0 left set: no new edge");
        c.Cpu.WriteData(TIFR0, 0x01);
        c.Board.RunCycles(300);
        Assert.That(asked, Is.EqualTo(2), "cleared, the next overflow triggers");
        // With clk/128 a conversion takes 13.5 ADC clocks, 1728 cycles: TOV0 is cleared and rises again five times in it
        c.Cpu.WriteData(ADCSRA, ADEN | ADATE | ADIF | 7);
        c.Cpu.WriteData(TIFR0, 0x01);
        for (var i = 0; !Busy(c); i++) { Assert.That(i, Is.LessThan(300)); c.Board.RunCycles(1); }
        for (var i = 0; i < 5; i++) { c.Cpu.WriteData(TIFR0, 0x01); c.Board.RunCycles(256); }
        Assert.That(Busy(c), Is.True, "still the same conversion");
        c.Board.RunCycles(600);
        Assert.That((asked, Busy(c), Done(c)), Is.EqualTo((3, false, true)), "one conversion; the edges inside it were ignored, and TOV0 set at its end starts none");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.9.2 / ATmega2560 26.8.3 ADIF: \"ADIF is cleared by writing a logical one to the flag. Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled\"")]
    public void Read_Modify_Write_Clears_A_Pending_Adif(string chip)
    {
        var c = Make(chip);
        // LDS, ORI ADIE, STS clears ADIF; a plain STS with ADIF zero keeps it
        c.Board.WithAsm(@"
            ; ADEN, ADSC, clk/2: done by cycle 60; then STS with ADIF zero, LDS; then LDS, ORI ADIE, STS
            ldi r16, 0xc1
            sts 0x7a, r16
            ldi r17, 60
        w1: dec r17
            brne w1
            ldi r16, 0x81
            sts 0x7a, r16
            lds r20, 0x7a
            lds r16, 0x7a
            ori r16, 0x08
            sts 0x7a, r16
            lds r21, 0x7a
        done: rjmp done");
        c.Board.RunCycles(400);
        Assert.That(c.Cpu.Mmio.Data[20] & ADIF, Is.EqualTo(ADIF), "STS with ADIF zero keeps it");
        Assert.That(c.Cpu.Mmio.Data[21] & ADIF, Is.Zero, "the read-modify-write cleared it");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P PRR / ATmega2560 PRR0 PRADC, and 24.2 / 26.1: \"The Power Reduction ADC bit, PRADC ... must be disabled by writing a logical zero to enable the ADC\"; PRR: the state frozen, the registers not written. A conversion in flight is held and goes on when PRADC is cleared")]
    public void Pradc_Freezes_The_Adc(string chip)
    {
        var c = Make(chip);
        c.Cpu.WriteData(ADMUX, 0x40);
        c.Adc.ChannelValues[0] = 2.5;
        c.Cpu.WriteData(ADCSRA, ADEN | ADSC | Clk2);
        c.Board.RunCycles(20);
        c.Cpu.WriteData(PRR, 0x01);
        c.Cpu.WriteData(ADMUX, 0x41);
        c.Cpu.WriteData(ADCSRA, Clk2);
        c.Board.RunCycles(200);
        Assert.That((Done(c), Busy(c)), Is.EqualTo((false, true)), "held, ADEN not cleared by the write");
        Assert.That(c.Cpu.ReadData(ADMUX), Is.EqualTo(0x40));
        c.Cpu.WriteData(PRR, 0x00);
        c.Board.RunCycles(40);
        Assert.That((Done(c), Result(c)), Is.EqualTo((true, 512)));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.6 c / ATmega2560 26.6 3: \"If another interrupt wakes up the CPU before the ADC conversion is complete, that interrupt will be executed, and an ADC Conversion Complete interrupt request will be generated when the ADC conversion completes. The CPU will remain in active mode until a new sleep command is executed\"")]
    public void Noise_Canceler_Woken_By_Another_Interrupt(string chip)
    {
        var c = Make(chip);
        c.Int0Port.SetPinValue(c.Int0Pin, false); // INT0 low level
        c.Adc.ChannelValues[0] = 2.5;
        c.Board.WithAsm($@"
                rjmp main
        .org 0x04
                rjmp int0
        .org 0x{c.AdcVector:x2}
                rjmp adc
        main:   ldi r16, 0x40
                sts 0x7c, r16
                ldi r16, 0x8f   ; ADEN, ADIE, clk/128
                sts 0x7a, r16
                ldi r16, 0x03   ; SMCR: SE, ADC noise reduction
                out 0x33, r16
                ldi r16, 0x01   ; EIMSK: INT0
                out 0x1d, r16
                sei
                sleep
        wait:   tst r22
                breq wait
        done:   rjmp done
        int0:   out 0x1d, r1
                inc r21
                mov r24, r22
                reti
        adc:    inc r22
                lds r25, 0x78
                lds r26, 0x79
                reti");
        c.Board.RunCycles(5000);
        Assert.Multiple(() =>
        {
            Assert.That(c.Cpu.Mmio.Data[21], Is.EqualTo(1), "INT0 served");
            Assert.That(c.Cpu.Mmio.Data[24], Is.Zero, "before the conversion ended");
            Assert.That(c.Cpu.Mmio.Data[22], Is.EqualTo(1), "then the ADC interrupt");
            Assert.That(c.Cpu.Mmio.Data[25] | c.Cpu.Mmio.Data[26] << 8, Is.EqualTo(512));
            Assert.That(c.Cpu.IsSleeping, Is.False);
        });
    }

    [TestCaseSource(nameof(Chips))]
    [Description("ATmega328P 24.6 / ATmega2560 26.6: \"Note that the ADC will not be automatically turned off when entering other sleep modes than Idle mode and ADC Noise Reduction mode\"")]
    public void Power_Down_Leaves_The_Adc_On(string chip)
    {
        var c = Make(chip);
        c.Int0Port.SetPinValue(c.Int0Pin, false);
        c.Adc.ChannelValues[0] = 2.5;
        c.Board.WithAsm(@"
                rjmp main
        .org 0x04
                out 0x1d, r1
                reti
        main:   ldi r16, 0x40
                sts 0x7c, r16
                ldi r16, 0xc7   ; ADEN, ADSC, clk/128
                sts 0x7a, r16
                ldi r16, 0x05   ; SMCR: SE, power-down
                out 0x33, r16
                ldi r16, 0x01
                out 0x1d, r16
                sei
                sleep
                lds r20, 0x7a
        wait:   lds r21, 0x7a
                sbrs r21, 4
                rjmp wait
        done:   rjmp done");
        c.Board.RunCycles(20_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(c.Cpu.Mmio.Data[20] & ADEN, Is.EqualTo(ADEN), "ADEN after the wake-up");
            Assert.That(c.Cpu.Mmio.Data[21] & ADIF, Is.EqualTo(ADIF), "the conversion ended after the wake-up");
            Assert.That(Result(c), Is.EqualTo(512));
        });
    }
}
