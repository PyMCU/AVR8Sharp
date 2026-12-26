using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), Ch 7 and Ch 34 rows whose ledger citations named tests that do not exist (InstructionTest
/// has no SEI, CLI, BST, ADIW, SBIW, FMUL, SBIC or LD_X test): the same statements on the Mega preset.
/// </summary>
[TestFixture]
public class Audit5M2560A_RegisterInstructionsTests
{
    private static ArduinoMegaSimulation Run(string asm)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(asm + "\n break");
        mega.RunToBreak();
        return mega;
    }

    [Test(Description = "7.4.1 I: \"The I-bit can also be set and cleared by the application with the SEI and CLI instructions\"; Ch 34 SEI \"I <- 1\", CLI \"I <- 0\"")]
    public void SeiAndCliSetAndClearI()
    {
        var mega = Run("sei\n in r20, 0x3F\n cli\n in r21, 0x3F");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x80));
            Assert.That(mega.Data[21] & 0x40, Is.Zero, "T cleared from r17 bit 0");
        });
    }

    [Test(Description = "7.4.1 T: \"A bit from a register in the Register File can be copied into T by the BST instruction, and a bit in T can be " +
                        "copied into a bit in a register in the Register File by the BLD instruction\"")]
    public void BstAndBldGoThroughT()
    {
        var mega = Run("ldi r16, 0x08\n bst r16, 3\n in r20, 0x3F\n clr r17\n bld r17, 6\n bst r17, 0\n bld r17, 6\n in r21, 0x3F");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x40), "T set from r16 bit 3");
            Assert.That(mega.Data[17], Is.Zero, "bit 6 set by BLD, then cleared again by T = 0");
            Assert.That(mega.Data[21] & 0x40, Is.Zero, "T cleared from r17 bit 0");
        });
    }

    [Test(Description = "7.5: \"One 16-bit output operand and one 16-bit result input\"; Ch 34 ADIW \"Rdh:Rdl <- Rdh:Rdl + K\" and SBIW " +
                        "\"Rdh:Rdl <- Rdh:Rdl - K\", flags Z, C, N, V, S")]
    public void AdiwAndSbiwWorkOnAWord()
    {
        var mega = Run(
            "ldi r24, 0xFF\n ldi r25, 0xFF\n adiw r24, 1\n in r20, 0x3F\n movw r2, r24\n" +
            "ldi r26, 0xFF\n ldi r27, 0x7F\n adiw r26, 1\n in r21, 0x3F\n movw r4, r26\n" +
            "clr r28\n clr r29\n sbiw r28, 1\n in r22, 0x3F\n movw r6, r28");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[2] | mega.Data[3] << 8, Is.Zero);
            Assert.That(mega.Data[20], Is.EqualTo(0x03), "Z and C");
            Assert.That(mega.Data[4] | mega.Data[5] << 8, Is.EqualTo(0x8000));
            Assert.That(mega.Data[21], Is.EqualTo(0x0C), "N and V, S = N xor V clear");
            Assert.That(mega.Data[6] | mega.Data[7] << 8, Is.EqualTo(0xFFFF));
            Assert.That(mega.Data[22], Is.EqualTo(0x15), "C, N and S");
        });
    }

    [Test(Description = "7.3: \"a powerful multiplier supporting both signed/unsigned multiplication and fractional format\"; Ch 34 FMUL, FMULS, " +
                        "FMULSU \"R1:R0 <- (Rd x Rr) << 1\", flags Z, C")]
    public void FractionalMultiplications()
    {
        var mega = Run(
            "ldi r16, 0x80\n ldi r17, 0x80\n fmul r16, r17\n movw r2, r0\n in r20, 0x3F\n" +
            "ldi r16, 0xC0\n ldi r17, 0x40\n fmuls r16, r17\n movw r4, r0\n in r21, 0x3F\n" +
            "ldi r16, 0x80\n ldi r17, 0xFF\n fmulsu r16, r17\n movw r6, r0\n in r22, 0x3F");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[2] | mega.Data[3] << 8, Is.EqualTo(0x8000), "1.0 x 1.0 in unsigned 1.7 format: 0x4000 << 1");
            Assert.That(mega.Data[20] & 0x03, Is.Zero);
            Assert.That(mega.Data[4] | mega.Data[5] << 8, Is.EqualTo(0xE000), "-0.5 x 0.5 = -0.25");
            Assert.That(mega.Data[21] & 0x03, Is.EqualTo(0x01), "C is bit 15 of the product before the shift");
            Assert.That(mega.Data[6] | mega.Data[7] << 8, Is.EqualTo(0x0100), "-128 x 255 = 0x8080, shifted");
            Assert.That(mega.Data[22] & 0x03, Is.EqualTo(0x01));
        });
    }

    [Test(Description = "7.2 / 7.5.1: X, Y and Z are 16-bit pointers into the data space: LD through X (R27:R26, low byte first) reads the byte it points to")]
    public void LdThroughX()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm("ldi r26, 0x34\n ldi r27, 0x12\n ld r20, X+\n ld r21, X\n break");
        mega.Data[0x1234] = 0xA5;
        mega.Data[0x1235] = 0x5A;
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0xA5));
            Assert.That(mega.Data[21], Is.EqualTo(0x5A));
        });
    }
}
