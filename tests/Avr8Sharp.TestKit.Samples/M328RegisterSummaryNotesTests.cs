using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B): the notes of the register summary (section 36) and the EEPROM size of Table 28-12,
/// on the Uno preset.
/// </summary>
[TestFixture]
public class M328RegisterSummaryNotesTests
{
    [Test(Description = "36 note 4: \"When using the I/O specific commands IN and OUT, the I/O addresses 0x00 - 0x3F must be used. When addressing I/O Registers as data space using LD and ST instructions, 0x20 must be added to these addresses ... For the Extended I/O space from 0x60 - 0xFF in SRAM, only the ST/STS/STD and LD/LDS/LDD instructions can be used\"")]
    public void In_And_Out_Reach_The_Io_Space_At_Data_Address_Plus_0x20()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0x5a
            out 0x1e, r16       ; GPIOR0, I/O 0x1E
            lds r17, 0x3e       ; the same register at data 0x3E
            ldi r16, 0xa5
            sts 0x4b, r16       ; GPIOR2 at data 0x4B
            in r18, 0x2b        ; I/O 0x2B
            ldi r16, 0x81
            sts 0x6b, r16       ; PCMSK0, extended I/O
            ldi r28, 0x6b
            clr r29
            ld r19, Y
            ldi r16, 0x42
            std Y+2, r16        ; PCMSK2 at 0x6D
            lds r20, 0x6d
            break");
        uno.RunToBreak();
        Assert.That(Enumerable.Range(17, 4).Select(r => uno.Cpu.ReadData((ushort)r)), Is.EqualTo(new byte[] { 0x5a, 0xa5, 0x81, 0x42 }));
    }

    [Test(Description = "36 notes 5 and 6: SP10, RWWSB and RWWSRE \"Only valid for ATmega88A/88PA/168A/168PA/328/328P\"; BODS and BODSE on the picoPower 328P: SP10 holds a one")]
    public void Sp10_Exists()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0x07
            out 0x3e, r16
            in r17, 0x3e
            break");
        uno.RunToBreak();
        Assert.That(uno.Cpu.ReadData(17), Is.EqualTo(0x07));
    }

    [Test(Description = "Table 28-12: ATmega328P EEPROM \"1Kbytes\", EEAMSB 9: address 0x3FF is written and read; 8.6.1 EEARH bits 7:2 read zero")]
    public void The_Eeprom_Has_1024_Bytes()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0xff
            out 0x22, r16       ; EEARH: only EEAR9:8 stay
            in r21, 0x22
            ldi r16, 0x03
            out 0x22, r16
            ldi r16, 0xff
            out 0x21, r16       ; EEAR = 0x3FF
            ldi r16, 0x5a
            out 0x20, r16
            sbi 0x1f, 2
            sbi 0x1f, 1
        wait:
            sbic 0x1f, 1
            rjmp wait
            clr r16
            out 0x20, r16
            sbi 0x1f, 0
            in r22, 0x20
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Cpu.ReadData(21), Is.EqualTo(0x03));
            Assert.That(uno.Cpu.ReadData(22), Is.EqualTo(0x5a));
        });
    }
}
