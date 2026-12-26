using AVR8Sharp.Core;
using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// SBI and CBI on the flag registers of the ADC, the comparator and the USI. Where a register's own description speaks it
/// wins over the register summary's note ("the CBI and SBI instructions will only operate on the specified bit"); where it
/// is silent the note stands.
/// </summary>
[TestFixture]
public class FlagBitsUnderSbiCbiTests
{
    // SBI A,b: 1001 1010 AAAA Abbb; CBI A,b: 1001 1000 AAAA Abbb
    static ushort Sbi(int io, int bit) => (ushort)(0x9A00 | (io << 3) | bit);
    static ushort Cbi(int io, int bit) => (ushort)(0x9800 | (io << 3) | bit);

    static AVR8Sharp.Core.Cpu Tiny(string chip) => chip switch
    {
        "t85" => new ATtiny85Simulation().Cpu,
        "t84" => ATtinyX4Simulation.ATtiny84().Cpu,
        _ => new ATtiny13Simulation().Cpu,
    };

    [TestCase("t85", true, Description = "ATtiny25/45/85 ADIF: \"Beware that if doing a Read-Modify-Write on ADCSRA, a pending interrupt can be disabled. This also applies if the SBI and CBI instructions are used.\"")]
    [TestCase("t13", true, Description = "ATtiny13A ADIF: the same sentence, SBI and CBI")]
    [TestCase("t84", false, Description = "ATtiny24/44/84 ADIF: \"... This also applies if the SBI instruction is used.\" Only SBI: for CBI the description is silent and the summary's note stands")]
    public void Adif_Under_Sbi_And_Cbi(string chip, bool cbiClears)
    {
        var cpu = Tiny(chip);
        cpu.Mmio.Data[0x26] = 0x18;          // ADIF and ADIE
        Opcodes.SBI(cpu, Sbi(0x06, 0));      // SBI ADCSRA, ADPS0
        Assert.That(cpu.ReadData(0x26) & 0x10, Is.Zero, "SBI clears a pending ADIF");
        cpu.Mmio.Data[0x26] = 0x18;
        Opcodes.CBI(cpu, Cbi(0x06, 3));      // CBI ADCSRA, ADIE
        Assert.That(cpu.ReadData(0x26) & 0x10, Is.EqualTo(cbiClears ? 0 : 0x10), cbiClears ? "CBI clears it too" : "CBI leaves it");
    }

    [Test(Description = "The megas' ADCSRA (0x7A) is out of reach of SBI and CBI: STS with ADIF written 0 keeps it, a read-modify-write by LDS, ORI, STS clears it")]
    public void Mega_Adcsra_Write_And_Read_Modify_Write()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi  r16, 0x08
            sts  0x7a, r16      ; ADIE, ADIF written 0
            lds  r20, 0x7a
            lds  r17, 0x7a
            ori  r17, 0x01
            sts  0x7a, r17      ; read-modify-write: ADIF written back as 1
            lds  r21, 0x7a
            break
        ");
        uno.Cpu.Mmio.Data[0x7a] = 0x10;      // ADIF pending
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[20] & 0x10, Is.EqualTo(0x10), "STS with a 0 in ADIF keeps it");
            Assert.That(uno.Data[21] & 0x10, Is.Zero, "the read-modify-write clears it");
        });
    }

    [TestCase("t85"), TestCase("t84"), TestCase("t13")]
    [Description("ACI: \"ACI is cleared by writing a logic one to the flag\"; the description has no warning about SBI and CBI, so the summary's note stands: SBI ACSR, ACIE and CBI ACSR, ACIS0 leave ACI set")]
    public void Aci_Under_Sbi_And_Cbi(string chip)
    {
        var cpu = Tiny(chip);
        cpu.Mmio.Data[0x28] |= 0x11;         // ACI, ACIS0
        Opcodes.SBI(cpu, Sbi(0x08, 3));
        Assert.That(cpu.ReadData(0x28) & 0x10, Is.EqualTo(0x10));
        Opcodes.CBI(cpu, Cbi(0x08, 0));
        Assert.That(cpu.ReadData(0x28) & 0x10, Is.EqualTo(0x10));
    }

    [TestCase("t85"), TestCase("t84")]
    [Description("USISR's flags: \"The flag will only be cleared by writing a logical one to the USIOIF bit\" (and the same of USISIF and USIPF), nothing about SBI and CBI: SBI USISR, USICNT0 and CBI USISR, USICNT1 leave them set")]
    public void Usisr_Flags_Under_Sbi_And_Cbi(string chip)
    {
        var cpu = Tiny(chip);
        cpu.Mmio.Data[0x2E] = 0xE2;          // USISIF, USIOIF, USIPF, counter 2
        Opcodes.SBI(cpu, Sbi(0x0E, 0));
        Assert.That(cpu.ReadData(0x2E) & 0xE0, Is.EqualTo(0xE0));
        Opcodes.CBI(cpu, Cbi(0x0E, 1));
        Assert.That(cpu.ReadData(0x2E) & 0xEF, Is.EqualTo(0xE1), "the flags kept, the counter bits as written");
    }
}
