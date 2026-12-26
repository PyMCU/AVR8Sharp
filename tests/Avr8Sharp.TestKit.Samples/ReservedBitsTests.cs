using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core.Utils;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Bits an I/O register does not have "will always read as zero" (register descriptions of each datasheet), whatever the
/// firmware writes: the masks of <see cref="ReservedBits"/>, applied by the board presets.
/// </summary>
[TestFixture]
public class ReservedBitsTests
{
    private static IEnumerable<TestCaseData> Chips()
    {
        // With the calibrated RC oscillator and RSTDISBL programmed, so that PB6, PB7 and PC6 are I/O pins: the fuses
        // that take them are tested in FusePinsTests
        yield return new TestCaseData((Func<AvrTestSimulation>)(() =>
        {
            var uno = new ArduinoUnoSimulation();
            uno.SelfProgramming.LowFuse = 0xE2;
            uno.SelfProgramming.HighFuse = 0x5E;
            return uno;
        }), ReservedBits.ATmega328P).SetName("ATmega328P");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ArduinoMegaSimulation()), ReservedBits.ATmega2560).SetName("ATmega2560");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ATtiny85Simulation()), ReservedBits.ATtiny85).SetName("ATtiny85");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => ATtinyX4Simulation.ATtiny84()), ReservedBits.ATtiny84).SetName("ATtiny84");
        yield return new TestCaseData((Func<AvrTestSimulation>)(() => new ATtiny13Simulation()), ReservedBits.ATtiny13A).SetName("ATtiny13A");
    }

    [TestCaseSource(nameof(Chips))]
    public void EveryRegister_BitsItDoesNotHaveReadZero(Func<AvrTestSimulation> board, (ushort Address, string Name, byte Bits)[] table)
    {
        var sim = board();
        var failures = new List<string>();
        foreach (var (address, name, bits) in table)
        {
            foreach (byte written in new byte[] { 0xFF, 0x00 })
            {
                sim.Cpu.WriteData(address, written);
                var read = sim.Cpu.ReadData(address);
                if ((read & ~bits) != 0)
                    failures.Add($"{name} (0x{address:X2}) after 0x{written:X2}: read 0x{read:X2}, bits 0x{bits:X2}");
            }
        }
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [TestCaseSource(nameof(Chips))]
    public void EveryRegister_ByStsInstruction(Func<AvrTestSimulation> board, (ushort Address, string Name, byte Bits)[] table)
    {
        // A sample through the instruction path: STS 0xFF and read back with LDS, for the registers with reserved bits
        // whose writes start nothing (no timed sequence, transfer or conversion)
        string[] quiet = ["PCMSK1", "PCMSK", "PCICR", "EICRA", "EIMSK", "GIMSK", "TIMSK0", "TIMSK2", "DIDR1", "DIDR0",
                          "PORTC", "PORTB", "PORTG", "DDRC", "DDRB", "DDRG", "TCCR0A", "TCCR1A", "GPIOR0"];
        var rows = table.Where(r => quiet.Contains(r.Name)).ToArray();
        var asm = string.Join("\n", rows.Select((r, i) => $"ldi r31, 0xFF\nsts 0x{r.Address:X4}, r31\nlds r{i}, 0x{r.Address:X4}"));
        var sim = board();
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak();
        for (var i = 0; i < rows.Length; i++)
            Assert.That(sim.Cpu.ReadData((ushort)i), Is.EqualTo(rows[i].Bits), rows[i].Name);
    }

    private static byte[] RunReadback(AvrTestSimulation sim, string asm)
    {
        sim.WithAsm(asm + "\nbreak");
        sim.RunToBreak();
        return Enumerable.Range(17, 8).Select(r => sim.Cpu.ReadData((ushort)r)).ToArray();
    }

    [Test]
    public void ATmega328P_RegistersFirmwareReadsBack()
    {
        var r = RunReadback(new ArduinoUnoSimulation(), @"
            ldi r16, 0xF6
            out 0x33, r16       ; SMCR: SM2:1 (power-save) and four reserved bits, no SE
            in r17, 0x33
            ldi r16, 0x9C
            out 0x35, r16       ; MCUCR: PUD and bits 7, 3, 2
            in r18, 0x35
            ldi r16, 0xFF
            out 0x1D, r16       ; EIMSK
            in r19, 0x1D
            sts 0x69, r16       ; EICRA
            lds r20, 0x69
            sts 0x68, r16       ; PCICR
            lds r21, 0x68
            sts 0x6C, r16       ; PCMSK1
            lds r22, 0x6C
            out 0x07, r16       ; DDRC
            out 0x08, r16       ; PORTC
            in r23, 0x08
            nop
            in r24, 0x06        ; PINC
        ");
        // PC6 is the reset pin with the Uno's fuses: "If PC6 is used as a reset pin, DDC6, PORTC6 and PINC6 will all read 0"
        Assert.That(r, Is.EqualTo(new byte[] { 0x06, 0x10, 0x03, 0x0F, 0x07, 0x7F, 0x3F, 0x3F }));
    }

    [Test]
    public void ATmega2560_RegistersFirmwareReadsBack()
    {
        var r = RunReadback(new ArduinoMegaSimulation(), @"
            ldi r16, 0xF6
            out 0x33, r16       ; SMCR
            in r17, 0x33
            ldi r16, 0x7C
            out 0x35, r16       ; MCUCR: PUD and bits 6, 5, 3, 2
            in r18, 0x35
            ldi r16, 0xFF
            out 0x1D, r16       ; EIMSK: all eight exist
            in r19, 0x1D
            sts 0x75, r16       ; XMCRB
            lds r20, 0x75
            sts 0x68, r16       ; PCICR
            lds r21, 0x68
            out 0x3B, r16       ; RAMPZ (I/O 0x3B)
            in r22, 0x3B
            out 0x13, r16       ; DDRG
            out 0x14, r16       ; PORTG
            in r23, 0x14
            nop
            in r24, 0x12        ; PING
        ");
        Assert.That(r, Is.EqualTo(new byte[] { 0x06, 0x10, 0xFF, 0x87, 0x07, 0x03, 0x3F, 0x3F }));
    }

    [Test]
    public void ATtiny85_RegistersFirmwareReadsBack()
    {
        var r = RunReadback(new ATtiny85Simulation(), @"
            ldi r16, 0xFF
            out 0x3B, r16       ; GIMSK
            in r17, 0x3B
            out 0x15, r16       ; PCMSK
            in r18, 0x15
            out 0x39, r16       ; TIMSK
            in r19, 0x39
            out 0x23, r16       ; DTPS1
            in r20, 0x23
            out 0x20, r16       ; PRR (after DTPS1: PRTIM1 freezes the dead time registers)
            in r21, 0x20
            out 0x17, r16       ; DDRB
            in r22, 0x17
            out 0x18, r16       ; PORTB
            in r23, 0x18
            nop
            in r24, 0x16        ; PINB
        ");
        // PB5 is RESET: "output driver and digital input are deactivated", so PINB5 reads 0
        Assert.That(r, Is.EqualTo(new byte[] { 0x60, 0x3F, 0x7E, 0x03, 0x0F, 0x3F, 0x3F, 0x1F }));
    }

    [Test]
    public void ATtiny84_RegistersFirmwareReadsBack()
    {
        var r = RunReadback(ATtinyX4Simulation.ATtiny84(), @"
            ldi r16, 0xFF
            out 0x3B, r16       ; GIMSK
            in r17, 0x3B
            out 0x20, r16       ; PCMSK1
            in r18, 0x20
            out 0x39, r16       ; TIMSK0
            in r19, 0x39
            out 0x22, r16       ; TCCR1C: FOC1A/B strobes read zero
            in r20, 0x22
            out 0x1F, r16       ; EEARH
            in r21, 0x1F
            out 0x17, r16       ; DDRB
            in r22, 0x17
            out 0x18, r16       ; PORTB
            in r23, 0x18
            nop
            in r24, 0x16        ; PINB
        ");
        Assert.That(r[0..3], Is.EqualTo(new byte[] { 0x70, 0x0F, 0x07 }));
        Assert.That(r[3] & ~0xC0, Is.Zero, "TCCR1C");
        // PB3 is RESET: "output driver and digital input are deactivated", so PINB3 reads 0
        Assert.That(r[4..], Is.EqualTo(new byte[] { 0x01, 0x0F, 0x0F, 0x07 }));
    }

    [Test]
    public void ATtiny44_EepromAddressHasEightBits()
    {
        var r = RunReadback(ATtinyX4Simulation.ATtiny44(), @"
            ldi r16, 0xFF
            out 0x1F, r16       ; EEARH: EEAR8 is reserved on the 24 and 44
            in r17, 0x1F
            out 0x1E, r16       ; EEARL
            in r18, 0x1E
        ");
        Assert.That(r[0..2], Is.EqualTo(new byte[] { 0x00, 0xFF }));
    }

    [Test]
    public void ATtiny13A_RegistersFirmwareReadsBack()
    {
        var r = RunReadback(new ATtiny13Simulation(), @"
            ldi r16, 0xC4
            out 0x35, r16       ; MCUCR: PUD and bits 7, 2
            in r17, 0x35
            ldi r16, 0xFF
            out 0x3B, r16       ; GIMSK
            in r18, 0x3B
            out 0x15, r16       ; PCMSK
            in r19, 0x15
            out 0x39, r16       ; TIMSK0
            in r20, 0x39
            out 0x1E, r16       ; EEARL: 64 bytes
            in r21, 0x1E
            out 0x17, r16       ; DDRB
            in r22, 0x17
            out 0x18, r16       ; PORTB
            in r23, 0x18
            nop
            in r24, 0x16        ; PINB
        ");
        // PB5 is RESET (Table 10-4): PINB5 reads 0
        Assert.That(r, Is.EqualTo(new byte[] { 0x40, 0x60, 0x3F, 0x0E, 0x3F, 0x3F, 0x3F, 0x1F }));
    }
}
