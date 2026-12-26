using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), Ch 7: the bits of RAMPZ and EIND, which the register summary (Ch 33) gives as
/// RAMPZ1:0 and EIND0 while 7.6.1 and 7.6.2 say "Unused bits in an implementation will always read as zero",
/// and the stack pointer at reset, on the Mega preset.
/// </summary>
[TestFixture]
public class Audit4M2560A_CpuCoreTests
{
    [Test(Description = "7.6.1: \"The actual number of bits is implementation dependent. Unused bits in an implementation will always read " +
                        "as zero\"; Ch 33 lists RAMPZ with RAMPZ1 and RAMPZ0 only: 0xFF reads 0x03, ELPM addresses 0x3xxxx with it, " +
                        "and ELPM Z+ from RAMPZ:Z = 0x03FFFF carries into no third bit")]
    public void RampzKeepsTwoBits()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0xFF
            out 0x3B, r16       ; RAMPZ
            in r20, 0x3B
            clr r30
            ldi r31, 0x01
            elpm r21, Z
            ldi r30, 0xFF
            ldi r31, 0xFF
            elpm r22, Z+
            in r23, 0x3B
            break");
        mega.Cpu.SetProgramByte(0x30100, 0x5A);
        mega.Cpu.SetProgramByte(0x3FFFF, 0xC3);
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x03));
            Assert.That(mega.Data[21], Is.EqualTo(0x5A), "RAMPZ1:0 = 11 address byte 0x30100");
            Assert.That(mega.Data[22], Is.EqualTo(0xC3));
            Assert.That(mega.Data[23], Is.Zero, "RAMPZ:Z wrapped to 0: RAMPZ2 is not implemented");
            Assert.That(mega.Data[30] | mega.Data[31], Is.Zero);
        });
    }

    [Test(Description = "7.6.2: \"The actual number of bits is implementation dependent. Unused bits in an implementation will always read " +
                        "as zero\"; Ch 33 lists EIND with EIND0 only: 0xFF reads 0x01 and EIJMP goes to word 0x10000 + Z")]
    public void EindKeepsOneBit()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0xFF
            out 0x3C, r16       ; EIND
            in r20, 0x3C
            ldi r30, 0x40
            clr r31
            eijmp");
        // BREAK (0x9598) at word 0x10040
        mega.Cpu.SetProgramByte(0x20080, 0x98);
        mega.Cpu.SetProgramByte(0x20081, 0x95);
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x01));
            Assert.That(mega.Cpu.Pc, Is.EqualTo(0x10040u));
        });
    }

    [Test(Description = "7.6: SPH \"Initial Value\" 0x21 and SPL 0xFF, \"Read/Write R/W\" for all sixteen bits; \"initial value of the " +
                        "stack pointer is the last address of the internal SRAM\"")]
    public void StackPointerStartsAt21FFAndAllBitsAreReadWrite()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            in r20, 0x3E
            in r21, 0x3D
            ldi r16, 0xFF
            out 0x3E, r16
            in r22, 0x3E
            ldi r16, 0x21
            out 0x3E, r16
            break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x21));
            Assert.That(mega.Data[21], Is.EqualTo(0xFF));
            Assert.That(mega.Data[22], Is.EqualTo(0xFF));
        });
    }
}
