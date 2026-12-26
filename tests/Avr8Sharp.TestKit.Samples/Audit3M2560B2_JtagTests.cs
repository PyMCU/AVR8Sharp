using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 28.6.1 MCUCR, JTD: "When this bit is zero, the JTAG interface is enabled if the JTAGEN Fuse is programmed. If this
/// bit is one, the JTAG interface is disabled. ... The application software must write this bit to the desired value twice
/// within four cycles to change its value", and 27.3 "When programmed, the input TAP signals are internally pulled high and
/// the JTAG is enabled": the edges the third audit added, the way back and the reset.
/// </summary>
[TestFixture]
public class Audit3M2560B2_JtagTests
{
    // Runs the code, then reads MCUCR into r20 and PINF into r19 with DDRF = 0xFF and PORTF = 0xFF
    private static (int Mcucr, int Pin) Run(ArduinoMegaSimulation mega, string code)
    {
        mega.Cpu.Pc = 0;
        mega.WithAsm($@"
            {code}
            LDI r16, 0xFF
            OUT 0x10, r16
            OUT 0x11, r16
            NOP
            IN r20, 0x35
            IN r19, 0x0F
            BREAK
        ");
        mega.RunToBreak();
        return (mega.Data[20], mega.Data[19]);
    }

    private static ArduinoMegaSimulation WithJtag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = 0x98;
        return mega;
    }

    private const string DisableJtag = "LDI r16, 0x80\nOUT 0x35, r16\nOUT 0x35, r16";

    [Test(Description = "28.6.1 JTD \"When this bit is zero, the JTAG interface is enabled if the JTAGEN Fuse is programmed\": JTD written " +
                        "to zero twice within four cycles takes PF4 to PF7 back; once does not")]
    public void JtdClearedTwiceEnablesJtagAgain()
    {
        var mega = WithJtag();
        Assert.That(Run(mega, DisableJtag), Is.EqualTo((0x80, 0xFF)), "disabled");
        Assert.That(Run(mega, "CLR r16\nOUT 0x35, r16"), Is.EqualTo((0x80, 0xFF)), "written to zero once");
        Assert.That(Run(mega, "CLR r16\nOUT 0x35, r16\nOUT 0x35, r16"), Is.EqualTo((0x00, 0x0F)), "written to zero twice");
    }

    [Test(Description = "28.6.1 MCUCR \"Initial Value 0\": a reset clears JTD, and with JTAGEN programmed the JTAG interface takes its pins again")]
    public void ResetEnablesJtagAgain()
    {
        var mega = WithJtag();
        Assert.That(Run(mega, DisableJtag), Is.EqualTo((0x80, 0xFF)));
        mega.Reset();
        Assert.That(Run(mega, ""), Is.EqualTo((0x00, 0x0F)));
    }

    [Test(Description = "28.6.1 MCUCR: bits 6, 5, 3 and 2 \"R\", \"Initial Value 0\": written ones read zero")]
    public void ReservedMcucrBitsReadZero()
    {
        Assert.That(Run(new ArduinoMegaSimulation(), "LDI r16, 0x6C\nOUT 0x35, r16").Mcucr, Is.Zero);
    }

    [Test(Description = "27.9.1 OCDR at I/O 0x31: the firmware writes it with OUT and reads the 7 LSB with IDRD in bit 7")]
    public void OcdrFromFirmware()
    {
        var mega = new ArduinoMegaSimulation();
        mega.Cpu.Pc = 0;
        mega.WithAsm(@"
            IN r21, 0x31
            LDI r16, 0x2A
            OUT 0x31, r16
            IN r22, 0x31
            BREAK
        ");
        mega.RunToBreak();
        Assert.That((mega.Data[21], mega.Data[22]), Is.EqualTo(((byte)0x00, (byte)0xAA)));
    }
}
