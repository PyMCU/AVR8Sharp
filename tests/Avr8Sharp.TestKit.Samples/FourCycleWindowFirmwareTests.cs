using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The four-cycle windows of the timed sequences, by firmware on the Mega preset (ATmega2560). One rule for all: an
/// enable bit set by a write is set for four whole clock cycles after it and cleared at the end of the fourth, so a
/// write in the fourth cycle is taken and the bit reads one through it; the fifth is too late. IVCE (14.4.1): "IVCE is
/// cleared by hardware four cycles after it is written" and "Within four cycles, write the desired value to IVSEL";
/// WDCE (12.4.2): "Within the next four clock cycles, write the WDE and Watchdog prescaler bits"; EEMPE (9.2.1.3):
/// "Within four clock cycles after setting EEMPE, write a logical one to EEPE"; CLKPCE (10.13.2): "CLKPCE is cleared
/// by hardware four cycles after it is written".
/// </summary>
[TestFixture]
public class FourCycleWindowFirmwareTests
{
    [Test(Description = "ATmega2560 MCUCR 14.4.1: \"Within four cycles, write the desired value to IVSEL\": OUT IVCE, three NOPs, OUT IVSEL " +
                        "writes IVSEL in the fourth cycle after IVCE, and the vectors move")]
    public void IvselWrittenInTheFourthCycleIsTaken()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r17, 0x01
            ldi r18, 0x02
            out 0x35, r17       ; IVCE
            nop
            nop
            nop
            out 0x35, r18       ; IVSEL, fourth cycle after the IVCE write
            in r20, 0x35
            break
        ");
        mega.RunToBreak();

        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0x02), "IVSEL set, IVCE cleared");
    }

    [Test(Description = "ATmega2560 MCUCR 14.4.1: \"IVCE is cleared by hardware four cycles after it is written\": it still reads one in the " +
                        "fourth cycle after the write, as CLKPCE does")]
    public void IvceReadsOneInTheFourthCycle()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r17, 0x01
            out 0x35, r17       ; IVCE
            nop
            nop
            nop
            in r20, 0x35        ; fourth cycle after the write
            in r21, 0x35        ; fifth
            break
        ");
        mega.RunToBreak();

        Assert.Multiple(() =>
        {
            Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0x01), "fourth cycle");
            Assert.That(mega.Cpu.ReadData(21), Is.Zero, "fifth cycle");
        });
    }

    [Test(Description = "Control: the CLKPR window of 10.13.2, worded the same, takes a CLKPS write in its fourth cycle")]
    public void ClkpsWrittenInTheFourthCycleIsTaken()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r17, 0x80
            ldi r18, 0x03
            sts 0x61, r17       ; CLKPCE, lands in the last cycle of STS
            nop
            nop
            sts 0x61, r18       ; CLKPS lands in the fourth cycle after
            lds r20, 0x61
            break
        ");
        mega.RunToBreak();

        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0x03));
    }

    [Test(Description = "12.4.2: \"1. In the same operation, write a logic one to the Watchdog change enable bit (WDCE) and WDE ... " +
                        "2. Within the next four clock cycles, write the WDE and Watchdog prescaler bits (WDP) as desired\". " +
                        "The second STS lands on the fourth cycle after the first (STS, NOP, NOP, STS), which is within the next four " +
                        "cycles: WDE clears. CLKPR takes the same timing (\"Within four cycles, write the desired value to CLKPS\").")]
    public void WriteOnTheFourthCycleAfterWdceIsTaken()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            LDI r16, 0x08
            STS 0x60, r16      ; WDE: set without the sequence
            LDI r16, 0x18
            LDI r17, 0x00
            STS 0x60, r16      ; WDCE | WDE
            NOP
            NOP
            STS 0x60, r17      ; fourth cycle after the first write
            LDS r20, 0x60
            LDI r16, 0x80
            LDI r17, 0x01
            STS 0x61, r16      ; CLKPCE, the same timing on CLKPR
            NOP
            NOP
            STS 0x61, r17
            LDS r21, 0x61
            BREAK");
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[21], Is.EqualTo(0x01), "CLKPR takes the write on the fourth cycle");
            Assert.That(mega.Data[20] & 0x08, Is.Zero, "WDTCSR should take it too: WDE cleared");
        });
    }

    [Test(Description = "ATmega2560 EECR 9.2.1.3: \"Within four clock cycles after setting EEMPE, write a logical one to EEPE\": OUT EEMPE, " +
                        "three NOPs, OUT EEPE writes EEPE in the fourth cycle after EEMPE, and the write starts")]
    public void EepeWrittenInTheFourthCycleStartsTheWrite()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x55
            out 0x20, r16       ; EEDR
            ldi r17, 0x04
            ldi r18, 0x02
            out 0x1F, r17       ; EEMPE
            nop
            nop
            nop
            out 0x1F, r18       ; EEPE, fourth cycle after the EEMPE write
            in r20, 0x1F
            break
        ");
        mega.RunToBreak();

        Assert.That(mega.Cpu.ReadData(20) & 0x02, Is.EqualTo(0x02), "EEPE set: the write is in progress");
    }
}
