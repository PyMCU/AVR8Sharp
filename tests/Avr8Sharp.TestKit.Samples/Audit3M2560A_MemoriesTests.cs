using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 datasheet (2549Q), Ch 7.5 and Ch 8 AVR Memories with the EEPROM and GPIOR register descriptions of
/// 9.2 and 9.3, on the Mega preset. EECR 0x1F, EEDR 0x20, EEARL 0x21, EEARH 0x22 (I/O).
/// </summary>
[TestFixture]
public class Audit3M2560A_MemoriesTests
{
    private static ArduinoMegaSimulation Run(string source)
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(source);
        mega.RunToBreak();
        return mega;
    }

    [Test(Description = "8: \"two main memory spaces, the Data Memory and the Program Memory space. In addition ... an EEPROM Memory\"; " +
                        "8.3.1: \"The EEPROM Access Registers are accessible in the I/O space\": address 0x300 holds three different " +
                        "bytes, read by LDS, LPM and the EEPROM registers through OUT and IN")]
    public void DataProgramAndEepromAreSeparateSpaces()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x11
            sts 0x0300, r16
            lds r20, 0x0300
            clr r30
            ldi r31, 0x03
            lpm r21, Z
            ldi r16, 0x03
            out 0x22, r16       ; EEARH
            clr r16
            out 0x21, r16       ; EEARL
            sbi 0x1F, 0         ; EERE
            in r22, 0x20        ; EEDR
            lds r23, 0x42       ; EEARH as data space
            break");
        mega.Cpu.SetProgramByte(0x300, 0x22);
        mega.Eeprom.Backend.WriteMemory(0x300, 0x33);
        mega.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x11));
            Assert.That(mega.Data[21], Is.EqualTo(0x22));
            Assert.That(mega.Data[22], Is.EqualTo(0x33));
            Assert.That(mega.Data[23], Is.EqualTo(0x03));
        });
    }

    [Test(Description = "7.5: \"each register is also assigned a data memory address ... the X-, Y- and Z-pointer registers can be set to " +
                        "index any register in the file\"; 8.2: \"The 32 general purpose working registers, 64 I/O registers, and the ... " +
                        "8,192 bytes of internal data SRAM ... are all accessible through all these addressing modes\"")]
    public void RegistersIoAndSramThroughEveryAddressingMode()
    {
        var mega = Run(@"
            ldi r16, 0x77
            ldi r26, 5
            clr r27
            st X, r16           ; r5 through X
            ldi r30, 16
            clr r31
            ld r18, Z           ; r16 through Z
            lds r19, 0x0005     ; r5 direct
            ldi r28, 0x3C
            clr r29
            ldi r17, 0x5A
            std Y+2, r17        ; GPIOR0 through Y with displacement
            in r20, 0x1E
            ldi r26, 0x4B
            st -X, r17          ; GPIOR1 with pre-decrement
            in r21, 0x2A
            ldi r30, 0xFF
            ldi r31, 0x21
            st Z+, r17          ; last SRAM byte with post-increment
            lds r22, 0x21FF
            sts 0x0200, r17     ; first SRAM byte
            ldi r28, 0x00
            ldi r29, 0x02
            ld r23, Y
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[5], Is.EqualTo(0x77), "ST X to r5");
            Assert.That(mega.Data[18], Is.EqualTo(0x77), "LD Z from r16");
            Assert.That(mega.Data[19], Is.EqualTo(0x77), "LDS from r5");
            Assert.That(mega.Data[20], Is.EqualTo(0x5A), "STD to GPIOR0");
            Assert.That(mega.Data[21], Is.EqualTo(0x5A), "ST -X to GPIOR1");
            Assert.That(mega.Data[22], Is.EqualTo(0x5A), "0x21FF is SRAM");
            Assert.That(mega.Data[23], Is.EqualTo(0x5A), "0x200 is SRAM");
            Assert.That(mega.Data[30] | mega.Data[31] << 8, Is.EqualTo(0x2200), "Z post-incremented");
        });
    }

    [Test(Description = "8.4: \"When using the I/O specific commands IN and OUT, the I/O addresses 0x00 - 0x3F must be used. When addressing " +
                        "I/O Registers as data space using LD and ST instructions, 0x20 must be added\"; \"All I/O locations may be accessed " +
                        "by the LD/LDS/LDD and ST/STS/STD instructions\"; extended I/O (0x60-0x1FF) by LD/ST only")]
    public void IoAddressesAndTheDataSpace()
    {
        var mega = Run(@"
            ldi r16, 0xA5
            out 0x3F, r16       ; SREG through OUT
            lds r20, 0x5F
            ldi r16, 0x00
            sts 0x5F, r16       ; SREG through STS
            in r21, 0x3F
            ldi r16, 0x3C
            out 0x2B, r16       ; GPIOR2 (data 0x4B)
            lds r22, 0x4B
            ldi r16, 0x80
            sts 0x74, r16       ; XMCRA, extended I/O
            lds r23, 0x74
            ldi r16, 0
            sts 0x74, r16
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0xA5));
            Assert.That(mega.Data[21], Is.Zero);
            Assert.That(mega.Data[22], Is.EqualTo(0x3C));
            Assert.That(mega.Data[23], Is.EqualTo(0x80));
        });
    }

    [Test(Description = "8.4.1: \"General Purpose I/O Registers within the address range 0x00 - 0x1F are directly bit-accessible using the " +
                        "SBI, CBI, SBIS, and SBIC instructions\"; 8.4: \"The CBI and SBI instructions work with registers 0x00 to 0x1F " +
                        "only\": GPIOR0 at I/O 0x1E, the top of that range")]
    public void Gpior0IsBitAccessible()
    {
        var mega = Run(@"
            ldi r16, 0x81
            out 0x1E, r16
            sbi 0x1E, 3
            in r20, 0x1E
            clr r21
            sbis 0x1E, 3
            ldi r21, 1
            cbi 0x1E, 7
            in r22, 0x1E
            clr r23
            sbic 0x1E, 7
            ldi r23, 1
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.EqualTo(0x89));
            Assert.That(mega.Data[21], Is.Zero, "SBIS skipped");
            Assert.That(mega.Data[22], Is.EqualTo(0x09));
            Assert.That(mega.Data[23], Is.Zero, "SBIC skipped");
        });
    }

    [Test(Description = "9.2.1.3 EECR: \"Bits 7:6 - Res: Reserved Bits. These bits are reserved bits and will always read as zero\"")]
    public void EecrBits7And6ReadZero()
    {
        var mega = Run(@"
            ldi r16, 0xC0
            out 0x1F, r16
            in r20, 0x1F
            lds r21, 0x3F
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20], Is.Zero);
            Assert.That(mega.Data[21], Is.Zero);
        });
    }

    [Test(Description = "9.2.1.3 EEMPE: \"When EEMPE has been written to one by software, hardware clears the bit to zero after four clock " +
                        "cycles\": it reads one in the fourth cycle after the write and zero in the fifth")]
    public void EempeReadsOneThroughTheFourthCycle()
    {
        var mega = Run(@"
            ldi r17, 0x04
            out 0x1F, r17
            nop
            nop
            nop
            in r20, 0x1F
            in r21, 0x1F
            break");
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x04, Is.EqualTo(0x04), "fourth cycle");
            Assert.That(mega.Data[21] & 0x04, Is.Zero, "fifth cycle");
        });
    }

    [Test(Description = "9.2.1.3 EEMPE: \"setting EEPE within four clock cycles will write ... If EEMPE is zero, setting EEPE will have no " +
                        "effect\": EEPE written in the fifth cycle after EEMPE programs nothing")]
    public void EepeInTheFifthCycleHasNoEffect()
    {
        var mega = Run(@"
            ldi r16, 0x55
            out 0x20, r16
            clr r16
            out 0x21, r16
            out 0x22, r16
            ldi r17, 0x04
            ldi r18, 0x02
            out 0x1F, r17
            nop
            nop
            nop
            nop
            out 0x1F, r18
            in r20, 0x1F
            break");
        mega.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[20] & 0x02, Is.Zero, "EEPE not set");
            Assert.That(mega.Eeprom.Backend.ReadMemory(0), Is.EqualTo(0xFF), "nothing programmed");
        });
    }
}
