using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Third datasheet audit, ATmega2560 11.8, 11.10.2 (PRR0) and 11.10.3 (PRR1) bit by bit, on the Mega preset: only what
/// the power management chapter says of each module (its clock stops, its registers can not be written, its state is
/// frozen and comes back as before).
/// </summary>
[TestFixture]
public class Audit3M2560B1_PowerReductionTests
{
    private const int PRR0 = 0x64, PRR1 = 0x65;

    // 11.8: "The associated registers can not be read or written"; "Waking up a module, which is done by cleaning the bit
    // in PRR, puts the module in the same state as before shutdown"
    [TestCase(PRR0, 7, 0xB8, TestName = "PRR0 bit 7 PRTWI: TWBR")]
    [TestCase(PRR0, 6, 0xB3, TestName = "PRR0 bit 6 PRTIM2: OCR2A")]
    [TestCase(PRR0, 5, 0x47, TestName = "PRR0 bit 5 PRTIM0: OCR0A")]
    [TestCase(PRR0, 3, 0x88, TestName = "PRR0 bit 3 PRTIM1: OCR1AL")]
    [TestCase(PRR0, 2, 0x4C, TestName = "PRR0 bit 2 PRSPI: SPCR")]
    [TestCase(PRR0, 1, 0xC4, TestName = "PRR0 bit 1 PRUSART0: UBRR0L")]
    [TestCase(PRR0, 0, 0x7C, TestName = "PRR0 bit 0 PRADC: ADMUX")]
    [TestCase(PRR1, 5, 0x128, TestName = "PRR1 bit 5 PRTIM5: OCR5AL")]
    [TestCase(PRR1, 4, 0xA8, TestName = "PRR1 bit 4 PRTIM4: OCR4AL")]
    [TestCase(PRR1, 3, 0x98, TestName = "PRR1 bit 3 PRTIM3: OCR3AL")]
    [TestCase(PRR1, 2, 0x134, TestName = "PRR1 bit 2 PRUSART3: UBRR3L")]
    [TestCase(PRR1, 1, 0xD4, TestName = "PRR1 bit 1 PRUSART2: UBRR2L")]
    [TestCase(PRR1, 0, 0xCC, TestName = "PRR1 bit 0 PRUSART1: UBRR1L")]
    [Description("11.8: \"Note that when the clock for a peripheral is stopped, then: ... The associated registers can not be read or written\"; " +
                 "11.10.2/11.10.3: \"Writing a logic one to this bit shuts down the ...\". A write while the bit is set changes nothing; " +
                 "once the bit is cleared the register takes a write again")]
    public void ARegisterOfTheStoppedModuleTakesNoWrite(int prr, int bit, int register)
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        cpu.WriteData((ushort)prr, (byte)(1 << bit));
        cpu.WriteData((ushort)register, 0x01);
        cpu.WriteData((ushort)prr, 0);
        var whileStopped = cpu.ReadData((ushort)register);
        cpu.WriteData((ushort)register, 0x01);
        Assert.Multiple(() =>
        {
            Assert.That(whileStopped, Is.Zero, "the write while stopped was lost");
            Assert.That(cpu.ReadData((ushort)register), Is.EqualTo(0x01), "the module takes writes again");
        });
    }

    [TestCase(PRR0, 5, 0x45, 0x46, TestName = "PRTIM0: Timer/Counter0")]
    [TestCase(PRR0, 3, 0x81, 0x84, TestName = "PRTIM1: Timer/Counter1")]
    [TestCase(PRR0, 6, 0xB1, 0xB2, TestName = "PRTIM2: Timer/Counter2, synchronous")]
    [TestCase(PRR1, 3, 0x91, 0x94, TestName = "PRTIM3: Timer/Counter3")]
    [TestCase(PRR1, 4, 0xA1, 0xA4, TestName = "PRTIM4: Timer/Counter4")]
    [TestCase(PRR1, 5, 0x121, 0x124, TestName = "PRTIMn5: Timer/Counter5")]
    [Description("11.8: \"The current state of the peripheral is frozen\"; 11.10.2/11.10.3 PRTIMn: \"When the Timer/Counter is enabled, " +
                 "operation will continue like before the shutdown\". A timer at clk/1 runs 50 cycles, is stopped for 150 and runs on: " +
                 "it has counted about 50, not 200")]
    public void AStoppedTimerFreezesAndCarriesOn(int prr, int bit, int tccrb, int tcntl)
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        cpu.WriteData((ushort)tccrb, 0x01);
        mega.RunCycles(50);
        cpu.WriteData((ushort)prr, (byte)(1 << bit));
        mega.RunCycles(150);
        cpu.WriteData((ushort)prr, 0);
        Assert.That(cpu.ReadData((ushort)tcntl), Is.InRange(45, 60));
    }

    [Test(Description = "11.10.2: PRR0 initial value 0; \"Bit 4 - Res: Reserved bit. This bit is reserved bit and will always read as zero\"; " +
                        "11.10.3: PRR1 initial value 0; \"Bit 7:6 - Res: Reserved bits. These bits are reserved and will always read as zero\"")]
    public void ReservedBitsReadZero()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        var initial0 = cpu.ReadData(PRR0);
        var initial1 = cpu.ReadData(PRR1);
        cpu.WriteData(PRR0, 0xFF);
        cpu.WriteData(PRR1, 0xFF);
        Assert.Multiple(() =>
        {
            Assert.That(initial0, Is.Zero);
            Assert.That(initial1, Is.Zero);
            Assert.That(cpu.ReadData(PRR0), Is.EqualTo(0xEF));
            Assert.That(cpu.ReadData(PRR1), Is.EqualTo(0x3F));
        });
    }

    [Test(Description = "11.10.2 PRADC: \"The analog comparator cannot use the ADC input MUX when the ADC is shut down\", for a channel " +
                        "that MUX5 selects (ADC9): ACO does not follow ADC9 while PRADC is set, and follows it again once PRADC is cleared")]
    public void ComparatorLosesAndGetsBackTheMux5Channel()
    {
        var mega = new ArduinoMegaSimulation();
        var cpu = mega.Cpu;
        cpu.WriteData(0x7C, 0x01);          // ADMUX: MUX = 001
        cpu.WriteData(0x7B, 0x48);          // ADCSRB: ACME, MUX5: ADC9
        cpu.WriteData(PRR0, 0x01);          // PRADC
        mega.Comparator.Ain0Volts = 2.0;
        mega.Comparator.Ain1Volts = 2.5;
        mega.Adc.ChannelValues[9] = 1.0;
        mega.Comparator.Update();
        mega.RunCycles(10);
        var stopped = cpu.ReadData(0x50) & 0x20;
        mega.Adc.ChannelValues[9] = 3.0;
        mega.Comparator.Update();
        mega.RunCycles(10);
        var stoppedHigh = cpu.ReadData(0x50) & 0x20;
        mega.Adc.ChannelValues[9] = 1.0;
        cpu.WriteData(PRR0, 0x00);
        mega.Comparator.Update();
        mega.RunCycles(10);
        Assert.Multiple(() =>
        {
            Assert.That(stoppedHigh, Is.EqualTo(stopped), "ADC9 does not reach the comparator under PRADC");
            Assert.That(cpu.ReadData(0x50) & 0x20, Is.EqualTo(0x20), "ADC9 at 1 V against AIN0 at 2 V once PRADC is cleared");
        });
    }
}
