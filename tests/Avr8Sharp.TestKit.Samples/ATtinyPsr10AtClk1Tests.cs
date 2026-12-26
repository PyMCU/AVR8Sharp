using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// PSR10 (PSR0 on the ATtiny85) without TSM on the ATtinies' presets: Timer/Counter0 at clk/1 is clocked by the system
/// clock past the prescaler the bit resets ("The Timer/Counter can be clocked directly by the system clock (by setting
/// the CS0[2:0] = 1)"), and counts every cycle as without the write.
/// </summary>
[TestFixture]
public class ATtinyPsr10AtClk1Tests
{
    private static byte[] Run(string chip, int psr)
    {
        AvrTestSimulation sim = chip switch { "ATtiny84" => ATtinyX4Simulation.ATtiny84(), "ATtiny85" => new ATtiny85Simulation(), _ => new ATtiny13Simulation() };
        var gtccr = chip switch { "ATtiny84" => 0x23, "ATtiny85" => 0x2c, _ => 0x28 };
        sim.WithAsm($"        rjmp main\n.org 0x40\nmain:\n        ldi r16, 1\n        out 0x33, r16\n        ldi r17, {psr}\n        nop\n" +
                    $"        out 0x{gtccr:x2}, r17\n        in r20, 0x32\n        in r21, 0x32\n        in r22, 0x32\nhang:   rjmp hang\n");
        sim.RunCycles(200);
        return sim.Data[20..23];
    }

    [Test]
    public void Psr10LeavesTimer0AtClk1Counting([Values("ATtiny84", "ATtiny85", "ATtiny13A")] string chip)
    {
        Assert.That(Run(chip, 1), Is.EqualTo(Run(chip, 0)));
    }
}

/// <summary>
/// ATtiny84 11.5 and 12.6: "if double buffering is disabled the CPU will access the OCRnx directly": OCR0A and OCR1A written
/// in a PWM mode with the timer stopped, then normal mode at clk/1: the value written is the one compared.
/// </summary>
[TestFixture]
public class ATtiny84BufferIntoImmediateModeTests
{
    [TestCase(0x50, 0x03, 0x53, 0x00, 0x56, -1, 0x58, 2, TestName = "Timer0Ocr0a")]
    [TestCase(0x4F, 0x01, 0x4E, 0x08, 0x4A, 0x4B, 0x2B, 2, TestName = "Timer1Ocr1a")]
    public void OcrWrittenInPwmIsComparedInNormalMode(int tccra, int pwmA, int tccrb, int pwmB, int ocr, int ocrHigh, int tifr, int flag)
    {
        var t = ATtinyX4Simulation.ATtiny84();
        var cpu = t.Cpu;
        cpu.WriteData((ushort)tccra, (byte)pwmA);
        cpu.WriteData((ushort)tccrb, (byte)pwmB);
        if (ocrHigh >= 0) cpu.WriteData((ushort)ocrHigh, 0);
        cpu.WriteData((ushort)ocr, 10);
        cpu.WriteData((ushort)tccra, 0);
        cpu.WriteData((ushort)tccrb, 1);
        Assert.That(cpu.ReadData((ushort)ocr), Is.EqualTo(10));
        t.RunCycles(6);
        Assert.That(cpu.Mmio.Data[tifr] & flag, Is.Zero, "no match on the old 0");
        t.RunCycles(10);
        Assert.That(cpu.Mmio.Data[tifr] & flag, Is.EqualTo(flag), "the match on 10");
    }
}
