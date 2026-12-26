using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Third datasheet audit: the rows of the ADC auto trigger table (ATmega328P Table 24-6, ATmega2560 Table 26-6)
/// with the real peripherals of the presets, and DIDR0 and DIDR2 bit by bit.
/// </summary>
[TestFixture]
public class Audit3AdcMegaBoardTests
{
    private const ushort ADCSRA = 0x7a, ADCSRB = 0x7b;

    private static (Cpu Cpu, AvrTestSimulation Board, Action<int> Fire) Make(string chip)
    {
        if (chip == "m328")
        {
            var uno = new ArduinoUnoSimulation();
            return (uno.Cpu, uno, row => Fire(uno.Cpu, uno, uno.Comparator, uno.PortD, 2, uno.PortB, 0, row));
        }
        var mega = new ArduinoMegaSimulation();
        return (mega.Cpu, mega, row => Fire(mega.Cpu, mega, mega.Comparator, mega.PortD, 0, mega.PortD, 4, row));
    }

    // Makes the flag of the given ADTS row rise through its own peripheral
    private static void Fire(Cpu cpu, AvrTestSimulation board, AnalogComparatorPeripheral comparator,
        GpioPort int0Port, int int0Pin, GpioPort icpPort, int icpPin, int row)
    {
        switch (row)
        {
            case 1: // ACI, ACIS = 00: any change of ACO
                comparator.Ain0Volts = 3.0;
                break;
            case 2: // INTF0, rising edge
                cpu.WriteData(0x69, 0x03);
                int0Port.SetPinValue((byte)int0Pin, true);
                break;
            case 3: // OCF0A
                cpu.WriteData(0x47, 0x10);
                cpu.WriteData(0x45, 0x01);
                break;
            case 4: // TOV0
                cpu.WriteData(0x45, 0x01);
                break;
            case 5: // OCF1B
                cpu.WriteData(0x8b, 0x00);
                cpu.WriteData(0x8a, 0x20);
                cpu.WriteData(0x81, 0x01);
                break;
            case 6: // TOV1
                cpu.WriteData(0x85, 0xff);
                cpu.WriteData(0x84, 0xe0);
                cpu.WriteData(0x81, 0x01);
                break;
            case 7: // ICF1, rising edge on ICP1
                cpu.WriteData(0x81, 0x41);
                icpPort.SetPinValue((byte)icpPin, true);
                break;
        }
    }

    private static readonly (ushort Register, byte Mask)[] Flags =
        [default, (0x50, 0x10), (0x3c, 0x01), (0x35, 0x02), (0x35, 0x01), (0x36, 0x04), (0x36, 0x01), (0x36, 0x20)];

    private static void Prepare(Cpu cpu, AvrTestSimulation board, string chip, int adts)
    {
        // AIN1 above AIN0 and the flags clear
        if (board is ArduinoUnoSimulation uno) { uno.Comparator.Ain1Volts = 2.5; uno.Comparator.Ain0Volts = 1.0; }
        if (board is ArduinoMegaSimulation mega) { mega.Comparator.Ain1Volts = 2.5; mega.Comparator.Ain0Volts = 1.0; }
        board.RunCycles(10);
        cpu.WriteData(0x50, 0x10);
        cpu.WriteData(ADCSRA, 0x87);
        cpu.WriteData(ADCSRB, (byte)adts);
        cpu.WriteData(ADCSRA, 0xa7); // ADEN, ADATE, clk/128
        Assert.That(cpu.ReadData(ADCSRA) & 0x40, Is.Zero, "nothing started yet");
    }

    [TestCase("m328", 1, Description = "ATmega328P Table 24-6: ADTS 001, Analog Comparator")]
    [TestCase("m328", 2, Description = "ATmega328P Table 24-6: ADTS 010, External Interrupt Request 0")]
    [TestCase("m328", 3, Description = "ATmega328P Table 24-6: ADTS 011, Timer/Counter0 Compare Match A")]
    [TestCase("m328", 4, Description = "ATmega328P Table 24-6: ADTS 100, Timer/Counter0 Overflow")]
    [TestCase("m328", 5, Description = "ATmega328P Table 24-6: ADTS 101, Timer/Counter1 Compare Match B")]
    [TestCase("m328", 6, Description = "ATmega328P Table 24-6: ADTS 110, Timer/Counter1 Overflow")]
    [TestCase("m328", 7, Description = "ATmega328P Table 24-6: ADTS 111, Timer/Counter1 Capture Event")]
    [TestCase("m2560", 1, Description = "ATmega2560 Table 26-6: ADTS 001, Analog Comparator")]
    [TestCase("m2560", 2, Description = "ATmega2560 Table 26-6: ADTS 010, External Interrupt Request 0")]
    [TestCase("m2560", 3, Description = "ATmega2560 Table 26-6: ADTS 011, Timer/Counter0 Compare Match A")]
    [TestCase("m2560", 4, Description = "ATmega2560 Table 26-6: ADTS 100, Timer/Counter0 Overflow")]
    [TestCase("m2560", 5, Description = "ATmega2560 Table 26-6: ADTS 101, Timer/Counter1 Compare Match B")]
    [TestCase("m2560", 6, Description = "ATmega2560 Table 26-6: ADTS 110, Timer/Counter1 Overflow")]
    [TestCase("m2560", 7, Description = "ATmega2560 Table 26-6: ADTS 111, Timer/Counter1 Capture Event")]
    public void Trigger_Source_Row(string chip, int adts)
    {
        var (cpu, board, fire) = Make(chip);
        Prepare(cpu, board, chip, adts);
        fire(adts);
        var (register, mask) = Flags[adts];
        for (var i = 0; (cpu.Mmio.Data[register] & mask) == 0; i++)
        {
            Assert.That(i, Is.LessThan(200_000), "the flag never rose");
            board.RunCycles(1);
        }
        Assert.That(cpu.ReadData(ADCSRA) & 0x40, Is.EqualTo(0x40), "\"A conversion will be triggered by the rising edge of the selected Interrupt Flag\"");
    }

    [TestCase("m328", 1)]
    [TestCase("m328", 3)]
    [TestCase("m328", 4)]
    [TestCase("m328", 5)]
    [TestCase("m328", 6)]
    [TestCase("m328", 7)]
    [TestCase("m2560", 1)]
    [TestCase("m2560", 3)]
    [TestCase("m2560", 4)]
    [TestCase("m2560", 5)]
    [TestCase("m2560", 6)]
    [TestCase("m2560", 7)]
    public void Unselected_Source_Starts_Nothing(string chip, int fired)
    {
        // INT0 selected (ADTS 010) and its pin left alone; the source of another row fires
        var (cpu, board, fire) = Make(chip);
        Prepare(cpu, board, chip, 2);
        fire(fired);
        var (register, mask) = Flags[fired];
        for (var i = 0; (cpu.Mmio.Data[register] & mask) == 0; i++)
        {
            Assert.That(i, Is.LessThan(200_000), "the flag never rose");
            board.RunCycles(1);
        }
        board.RunCycles(4);
        Assert.That(cpu.ReadData(ADCSRA) & 0x40, Is.Zero, "24.9.4: \"the value of these bits selects which source will trigger an ADC conversion\"");
    }

    [Test(Description = "Unselected INT0: with ADTS 111 (capture) an INT0 edge starts nothing")]
    public void Unselected_Int0_Starts_Nothing()
    {
        foreach (var chip in new[] { "m328", "m2560" })
        {
            var (cpu, board, fire) = Make(chip);
            Prepare(cpu, board, chip, 7);
            fire(2);
            board.RunCycles(10);
            Assert.That(cpu.Mmio.Data[0x3c] & 1, Is.EqualTo(1), chip);
            Assert.That(cpu.ReadData(ADCSRA) & 0x40, Is.Zero, chip);
        }
    }

    [Test(Description = "ATmega328P 24.9.5 DIDR0 bits 5:0: \"When this bit is written logic one, the digital input buffer on the corresponding ADC pin is disabled. The corresponding PIN Register bit will always read as zero when this bit is set\" (ADC5..0 = PC5..0)")]
    public void Mega328_Didr0_Bit_By_Bit()
    {
        for (var bit = 0; bit < 6; bit++)
        {
            var uno = new ArduinoUnoSimulation();
            for (var pin = 0; pin < 6; pin++) uno.PortC.SetPinValue((byte)pin, true);
            uno.Cpu.WriteData(0x7e, (byte)(1 << bit));
            uno.RunCycles(4);
            Assert.That(uno.Cpu.ReadData(0x26), Is.EqualTo(0x3f & ~(1 << bit)), $"ADC{bit}D");
        }
    }

    [Test(Description = "ATmega2560 26.8.6 DIDR0 (ADC7..0 = PF7..0) and 26.8.7 DIDR2 (ADC15..8 = PK7..0): the PIN bit of each disabled pin reads zero")]
    public void Mega2560_Didr0_And_Didr2_Bit_By_Bit()
    {
        foreach (var (didr, pinx, name) in new[] { ((ushort)0x7e, (ushort)0x2f, "DIDR0/PINF"), ((ushort)0x7d, (ushort)0x106, "DIDR2/PINK") })
        {
            for (var bit = 0; bit < 8; bit++)
            {
                var mega = new ArduinoMegaSimulation();
                var port = didr == 0x7e ? mega.PortF : mega.PortK;
                for (var pin = 0; pin < 8; pin++) port.SetPinValue((byte)pin, true);
                mega.Cpu.WriteData(didr, (byte)(1 << bit));
                mega.RunCycles(4);
                Assert.That(mega.Cpu.ReadData(didr), Is.EqualTo(1 << bit), $"{name}: bit {bit} is R/W");
                Assert.That(mega.Cpu.ReadData(pinx), Is.EqualTo(0xff & ~(1 << bit)), $"{name} bit {bit}");
            }
        }
    }
}
