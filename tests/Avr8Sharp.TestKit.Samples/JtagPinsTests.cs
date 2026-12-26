using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560: PF4 to PF7 are TCK, TMS, TDO and TDI, and "When the JTAG interface is enabled, this pin can not be used as an
/// I/O pin". "JTD: JTAG Interface Disable. When this bit is zero, the JTAG interface is enabled if the JTAGEN Fuse is
/// programmed. If this bit is one, the JTAG interface is disabled. ... The application software must write this bit to the
/// desired value twice within four cycles to change its value."
/// </summary>
[TestFixture]
public class JtagPinsTests
{
    // The JTD writes, then 0xFF to DDRF and PORTF; MCUCR, DDRF, PORTF and PINF in r20, r17, r18 and r19
    private static (int Mcucr, int Ddr, int Port, int Pin) Run(AvrTestSimulation sim, string jtdWrites)
    {
        sim.Cpu.Pc = 0;
        sim.WithAsm($@"
            LDI r16, 0x80
            {jtdWrites}
            LDI r16, 0xFF
            OUT 0x10, r16
            OUT 0x11, r16
            NOP
            IN r20, 0x35
            IN r17, 0x10
            IN r18, 0x11
            IN r19, 0x0F
            BREAK
        ");
        sim.RunToBreak();
        return (sim.Data[20], sim.Data[17], sim.Data[18], sim.Data[19]);
    }

    private static ArduinoMegaSimulation WithJtag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = 0x98;   // the Mega's 0xD8 with JTAGEN programmed
        return mega;
    }

    [Test(Description = "The Mega's fuses leave JTAG off: port F is an ordinary port")]
    public void MegaFusesLeavePortFAlone()
    {
        Assert.That(Run(new ArduinoMegaSimulation(), ""), Is.EqualTo((0x00, 0xFF, 0xFF, 0xFF)));
    }

    [Test(Description = "JTAGEN programmed: PF4 to PF7 are not driven and read 0 in PINF; DDRF and PORTF keep what is written")]
    public void JtagenTakesPf4ToPf7()
    {
        Assert.That(Run(WithJtag(), ""), Is.EqualTo((0x00, 0xFF, 0xFF, 0x0F)));
    }

    [Test(Description = "JTD written once does not change")]
    public void JtdWrittenOnce()
    {
        Assert.That(Run(WithJtag(), "OUT 0x35, r16"), Is.EqualTo((0x00, 0xFF, 0xFF, 0x0F)));
    }

    [Test(Description = "JTD written twice within four cycles disables JTAG and gives port F back")]
    public void JtdWrittenTwice()
    {
        Assert.That(Run(WithJtag(), "OUT 0x35, r16\nOUT 0x35, r16"), Is.EqualTo((0x80, 0xFF, 0xFF, 0xFF)));
    }

    [Test(Description = "\"write this bit to the desired value twice within four cycles\": the second write in the fourth cycle after the first is taken")]
    public void JtdWrittenAgainInTheFourthCycle()
    {
        Assert.That(Run(WithJtag(), "OUT 0x35, r16\nNOP\nNOP\nNOP\nOUT 0x35, r16"), Is.EqualTo((0x80, 0xFF, 0xFF, 0xFF)));
    }

    [Test(Description = "JTD written twice, the second time five cycles after the first, does not change")]
    public void JtdWrittenTooLate()
    {
        Assert.That(Run(WithJtag(), "OUT 0x35, r16\nNOP\nNOP\nNOP\nNOP\nOUT 0x35, r16"), Is.EqualTo((0x00, 0xFF, 0xFF, 0x0F)));
    }

    [Test(Description = "JTD follows its timed sequence on the Mega's own fuses too, and a reset clears it")]
    public void JtdSequenceWithoutJtagen()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(Run(mega, "OUT 0x35, r16").Mcucr, Is.Zero, "once");
        Assert.That(Run(mega, "OUT 0x35, r16\nOUT 0x35, r16").Mcucr, Is.EqualTo(0x80), "twice");
        mega.Reset();
        Assert.That(mega.Data[0x55], Is.Zero, "after a reset");
    }

    [Test(Description = "PUD and IVSEL keep their own rules beside JTD")]
    public void OtherMcucrBits()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(Run(mega, "LDI r16, 0x90\nOUT 0x35, r16\nOUT 0x35, r16").Mcucr, Is.EqualTo(0x90), "JTD and PUD");
    }

    // "The CPU can transfer a byte to the debugger by writing to this location. At the same time, an internal flag; I/O
    // Debug Register Dirty - IDRD - is set ... When the CPU reads the OCDR Register the 7 LSB will be from the OCDR
    // Register, while the MSB is the IDRD bit. The debugger clears the IDRD bit when it has read the information."
    [Test(Description = "OCDR: a write sets IDRD, which reads in bit 7 beside the seven low bits written")]
    public void OcdrSetsIdrd()
    {
        var mega = new ArduinoMegaSimulation();
        Assert.That(mega.Cpu.ReadData(0x51), Is.Zero, "after the reset");
        mega.Cpu.WriteData(0x51, 0x05);
        Assert.That(mega.Cpu.ReadData(0x51), Is.EqualTo(0x85));
        mega.Cpu.WriteData(0x51, 0xFA);
        Assert.That(mega.Cpu.ReadData(0x51), Is.EqualTo(0xFA));
        mega.Reset();
        Assert.That(mega.Cpu.ReadData(0x51), Is.Zero, "after a reset");
    }
}
