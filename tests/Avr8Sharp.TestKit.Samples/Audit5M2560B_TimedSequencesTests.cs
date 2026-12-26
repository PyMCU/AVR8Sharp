using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit, ATmega2560 chapters 10, 12 and 28.6.1: the three timed sequences of the core (CLKPCE, WDCE, JTD)
/// by firmware, the second write at the cycle before, of and after the end of the window, made by STS (CLKPR and WDTCSR
/// are beyond OUT's reach) and, for MCUCR, by OUT and by STS; the enable bits read by LDS in its second cycle. An STS or
/// LDS makes its access in its second cycle, so "STS; NOP; NOP; STS" puts the second write four cycles after the first.
/// </summary>
[TestFixture]
public class Audit5M2560B_TimedSequencesTests
{
    private static ArduinoMegaSimulation Run(string asm)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(asm);
        mega.RunToBreak();
        return mega;
    }

    private static string Nops(int n) => string.Concat(Enumerable.Repeat("nop\n", n));

    [TestCase(1, 0x80, TestName = "CLKPCE read by LDS in the third cycle after the write: one")]
    [TestCase(2, 0x80, TestName = "CLKPCE read by LDS in the fourth cycle after the write: one")]
    [TestCase(3, 0x00, TestName = "CLKPCE read by LDS in the fifth cycle after the write: zero")]
    [Description("10.13.2 CLKPR: \"CLKPCE is cleared by hardware four cycles after it is written\"; the project's reading takes the " +
                 "second write up to the fourth cycle and the bit reads one through it")]
    public void ClkpceReadByLds(int nops, int expected)
    {
        var mega = Run($"ldi r16, 0x80\nsts 0x61, r16\n{Nops(nops)}lds r20, 0x61\nbreak");
        Assert.That(mega.Data[20], Is.EqualTo(expected));
    }

    [TestCase(1, 0x03, TestName = "CLKPS by STS three cycles after CLKPCE: taken")]
    [TestCase(2, 0x03, TestName = "CLKPS by STS four cycles after CLKPCE: taken")]
    [TestCase(3, 0x00, TestName = "CLKPS by STS five cycles after CLKPCE: refused")]
    [Description("10.12: \"Write the Clock Prescaler Change Enable (CLKPCE) bit to one and all other bits in CLKPR to zero. Within four " +
                 "cycles, write the desired value to CLKPS while writing a zero to CLKPCE\"")]
    public void ClkpsBySts(int nops, int expected)
    {
        var mega = Run($"ldi r16, 0x80\nldi r17, 0x03\nsts 0x61, r16\n{Nops(nops)}sts 0x61, r17\nlds r20, 0x61\nbreak");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(expected));
            Assert.That(mega.Clock!.Frequency, Is.EqualTo(expected == 3 ? 2_000_000u : 16_000_000u));
        });
    }

    [Test(Description = "10.13.2: \"Rewriting the CLKPCE bit within this time-out period does neither extend the time-out period, nor clear " +
                        "the CLKPCE bit\", by firmware: CLKPCE at C, again at C + 2, CLKPCE still reads one at C + 4 and CLKPS at C + 6 is refused; " +
                        "CLKPS at C + 4 is taken")]
    public void ClkpceRewriteByFirmware()
    {
        var late = Run("ldi r16, 0x80\nldi r17, 0x03\nsts 0x61, r16\nsts 0x61, r16\nlds r20, 0x61\nsts 0x61, r17\nlds r21, 0x61\nbreak");
        // writes at C, C + 2, the LDS reads in C + 4, the CLKPS write at C + 6
        var inTime = Run("ldi r16, 0x80\nldi r17, 0x03\nsts 0x61, r16\nsts 0x61, r16\nsts 0x61, r17\nlds r21, 0x61\nbreak");
        Assert.Multiple(() =>
        {
            Assert.That(late.Data[20], Is.EqualTo(0x80), "the rewrite does not clear CLKPCE");
            Assert.That(late.Data[21], Is.Zero, "the rewrite does not extend the window");
            Assert.That(inTime.Data[21], Is.EqualTo(0x03), "CLKPS at C + 4 after a rewrite at C + 2");
        });
    }

    [Test(Description = "10.13.2: \"The CLKPCE bit is only updated when the other bits in CLKPR are simultaneously written to zero\", by " +
                        "firmware: STS 0x81 sets nothing, and a CLKPS write right after it is refused")]
    public void ClkpceWithAnotherBitByFirmware()
    {
        var mega = Run("ldi r16, 0x81\nldi r17, 0x03\nsts 0x61, r16\nlds r20, 0x61\nsts 0x61, r17\nlds r21, 0x61\nbreak");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.Zero);
            Assert.That(mega.Data[21], Is.Zero);
        });
    }

    [TestCase(1, 0x18, TestName = "WDCE read by LDS in the third cycle after WDCE|WDE: one")]
    [TestCase(2, 0x18, TestName = "WDCE read by LDS in the fourth cycle after WDCE|WDE: one")]
    [TestCase(3, 0x08, TestName = "WDCE read by LDS in the fifth cycle after WDCE|WDE: zero")]
    [Description("12.5.2 WDCE: \"Once written to one, hardware will clear WDCE after four clock cycles\"")]
    public void WdceReadByLds(int nops, int expected)
    {
        var mega = Run($"ldi r16, 0x18\nsts 0x60, r16\n{Nops(nops)}lds r20, 0x60\nbreak");
        Assert.That(mega.Data[20], Is.EqualTo(expected));
    }

    [TestCase(1, 0x0D, TestName = "WDP by STS three cycles after WDCE|WDE: taken")]
    [TestCase(2, 0x0D, TestName = "WDP by STS four cycles after WDCE|WDE: taken")]
    [TestCase(3, 0x08, TestName = "WDP by STS five cycles after WDCE|WDE: refused")]
    [Description("12.4.2: \"2. Within the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired, but with the " +
                 "WDCE bit cleared\": the prescaler as well as WDE; read after the window has closed")]
    public void WdpBySts(int nops, int expected)
    {
        var mega = Run($"ldi r16, 0x18\nldi r17, 0x0D\nsts 0x60, r16\n{Nops(nops)}sts 0x60, r17\n{Nops(4)}lds r20, 0x60\nbreak");
        Assert.That(mega.Data[20], Is.EqualTo(expected));
    }

    // JTD: OUT writes in its only cycle, STS in its second; the firmware sets JTD twice and reads MCUCR by IN and by LDS
    [TestCase("out 0x35, r16", 3, "out 0x35, r16", 0x80, TestName = "JTD by OUT then OUT four cycles later: changed")]
    [TestCase("out 0x35, r16", 4, "out 0x35, r16", 0x00, TestName = "JTD by OUT then OUT five cycles later: unchanged")]
    [TestCase("sts 0x55, r16", 2, "sts 0x55, r16", 0x80, TestName = "JTD by STS then STS four cycles later: changed")]
    [TestCase("sts 0x55, r16", 3, "sts 0x55, r16", 0x00, TestName = "JTD by STS then STS five cycles later: unchanged")]
    [TestCase("out 0x35, r16", 2, "sts 0x55, r16", 0x80, TestName = "JTD by OUT then STS four cycles later: changed")]
    [TestCase("out 0x35, r16", 3, "sts 0x55, r16", 0x00, TestName = "JTD by OUT then STS five cycles later: unchanged")]
    [TestCase("sts 0x55, r16", 3, "out 0x35, r16", 0x80, TestName = "JTD by STS then OUT four cycles later: changed")]
    [TestCase("sts 0x55, r16", 4, "out 0x35, r16", 0x00, TestName = "JTD by STS then OUT five cycles later: unchanged")]
    [Description("28.6.1 MCUCR JTD: \"The application software must write this bit to the desired value twice within four cycles to change " +
                 "its value\", with JTAGEN programmed")]
    public void JtdTwice(string first, int nops, string second, int expected)
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = 0x98;   // JTAGEN programmed
        mega.WithAsm($@"
            ldi r16, 0x80
            {first}
            {Nops(nops)}
            {second}
            in r20, 0x35
            lds r21, 0x55
            break");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(expected), "IN");
            Assert.That(mega.Data[21], Is.EqualTo(expected), "LDS");
        });
    }

    [Test(Description = "12.5.2 WDCE: \"Once written to one, hardware will clear WDCE after four clock cycles\"; the second write of the " +
                        "sequence writes WDCE zero, which the text does not say clears it (CLKPCE's description does say its CLKPS write " +
                        "clears CLKPCE). The emulator keeps WDCE reading one through the fourth cycle after the opening write")]
    public void WdceAfterTheSecondWriteOfTheSequence()
    {
        var mega = Run("ldi r16, 0x18\nldi r17, 0x0D\nsts 0x60, r16\nsts 0x60, r17\nlds r20, 0x60\nlds r21, 0x60\nbreak");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x1D), "read in the fourth cycle after the opening write: WDCE still one");
            Assert.That(mega.Data[21], Is.EqualTo(0x0D), "the sixth: cleared, and the new prescaler kept");
        });
    }

    [Test(Description = "12.4.2 step 2: \"Within the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired ... " +
                        "This must be done in one operation\": the text does not say a further write inside the same four cycles is refused; " +
                        "the emulator takes every write until the window closes")]
    public void ASecondChangeInsideTheWindowIsTaken()
    {
        var mega = Run("ldi r16, 0x18\nldi r17, 0x0D\nldi r18, 0x0E\nsts 0x60, r16\nsts 0x60, r17\nsts 0x60, r18\nnop\nnop\nlds r20, 0x60\nbreak");
        Assert.That(mega.Data[20], Is.EqualTo(0x0E));
    }
}
