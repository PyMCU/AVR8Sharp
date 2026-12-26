using AVR8Sharp.Core.Utils;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 chapter 33, Register Summary (Atmel-2549Q pages 399 to 403), and the reach of IN, OUT, SBI, CBI, SBIS and SBIC
/// (8.4 and the chapter 34 rows). Fifth audit pass: the reset values after the registers were written, the bits a register
/// does not have through every instruction that writes it, and SBI and CBI on flag registers and PINx.
/// </summary>
[TestFixture]
public class Audit5M2560E_RegisterSummaryTests
{
    // The registers whose own description gives a determinate value for every bit: name, value
    private static readonly Dictionary<string, byte> NonZeroInitial = new()
    {
        ["UCSR3C"] = 0x06, ["UCSR2C"] = 0x06, ["UCSR1C"] = 0x06, ["UCSR0C"] = 0x06,
        ["UCSR3A"] = 0x20, ["UCSR2A"] = 0x20, ["UCSR1A"] = 0x20, ["UCSR0A"] = 0x20,
        ["TWDR"] = 0xFF, ["TWAR"] = 0xFE, ["TWSR"] = 0xF8, ["SPL"] = 0xFF,
    };

    // No determinate initial value: PINx "N/A", OSCCAL the calibration byte, MCUSR by reset source, EEAR "X"; EECR below
    private static readonly string[] NoInitial = ["PINA", "PINB", "PINC", "PIND", "PINE", "PINF", "PING", "PINH", "PINJ", "PINK",
                                                  "PINL", "OSCCAL", "MCUSR", "EEARH", "EEARL", "EECR"];

    [Test(Description = "33 and each register's description: every register returns to its initial value on a reset, also after it " +
                        "was written (the existing row test resets a chip that never wrote them)")]
    public void EveryRegisterReturnsToItsInitialValueAfterBeingWritten()
    {
        var mega = new ArduinoMegaSimulation();
        var rows = ReservedBits.ATmega2560.Where(r => !NoInitial.Contains(r.Name)).ToArray();
        foreach (var (address, name, _) in rows)
        {
            var initial = NonZeroInitial.GetValueOrDefault(name, (byte)0);
            mega.Cpu.WriteData(address, (byte)~initial);
            mega.Data[address] = (byte)~initial;
        }
        mega.Data[0x5E] = 0x00;
        mega.Cpu.Reset();

        // Read as firmware would, through the read hooks, low byte before high byte (the 16-bit registers' TEMP)
        var failures = rows.OrderBy(r => r.Address).ToArray()
            .Select(r => (r.Name, r.Address, Want: NonZeroInitial.GetValueOrDefault(r.Name, (byte)0), Got: mega.Cpu.ReadData(r.Address)))
            .Where(x => x.Got != x.Want)
            .Select(x => $"{x.Name} (0x{x.Address:X3}): 0x{x.Got:X2}, initial 0x{x.Want:X2}")
            .ToList();
        if (mega.Cpu.ReadData(0x5E) != 0x21) failures.Add($"SPH: 0x{mega.Cpu.ReadData(0x5E):X2}, initial 0x21");
        // EECR: 0 0 X X 0 0 X 0 (EEPM1:0 and EEPE "X")
        if ((mega.Data[0x3F] & 0b1100_1101) != 0) failures.Add($"EECR: 0x{mega.Data[0x3F]:X2}, bits 7, 6, 3, 2, 0 initial 0");
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "33: PORTG and DDRG (0x14, 0x13) show bits 7:6 as \"-\", XMCRB bits 6:3, EIND bits 7:1, PCIFR bits 7:3: " +
                        "SBI, ST X, STD Y+q, ST -Z and OUT on those bits leave them reading zero")]
    public void ReservedBitsStayZeroThroughSbiAndIndirectStores()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            sbi 0x14, 7         ; PORTG7 does not exist
            sbi 0x14, 6
            in r17, 0x14
            sbi 0x13, 7         ; DDRG7
            in r18, 0x13
            ldi r16, 0xFF
            ldi r26, 0x34
            ldi r27, 0x00
            st X, r16           ; PORTG
            lds r19, 0x34
            ldi r28, 0x30
            ldi r29, 0x00
            std Y+3, r16        ; DDRG
            lds r20, 0x33
            ldi r30, 0x76
            ldi r31, 0x00
            st -Z, r16          ; XMCRB at 0x75
            lds r21, 0x75
            out 0x3C, r16       ; EIND, one bit
            in r22, 0x3C
            ldi r28, 0x1B
            std Y+0x20, r16     ; PCIFR through STD, 0x3B
            lds r23, 0x3B
            break");
        mega.RunToBreak();
        var r = Enumerable.Range(17, 7).Select(i => mega.Cpu.ReadData((ushort)i)).ToArray();
        Assert.That(r, Is.EqualTo(new byte[] { 0x00, 0x00, 0x3F, 0x3F, 0x87, 0x01, 0x00 }));
    }

    [Test(Description = "8.4: \"unlike most other AVRs, the CBI and SBI instructions will only operate on the specified bit, and can " +
                        "therefore be used on registers containing such Status Flags\": CBI on INTF1 leaves INTF0 set (note 3 of 33 says " +
                        "the opposite; 8.4, 13.1 and 13.2.2 outweigh it)")]
    public void CbiOnEifrLeavesTheOtherFlag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x03
            sts 0x69, r16       ; INT0 rising
        w:  sbis 0x1C, 0
            rjmp w
            cbi 0x1C, 1
            in r20, 0x1C
            break");
        mega.RunInstructions(10);
        mega.PortD.SetPinValue(0, true);
        mega.RunToBreak();
        Assert.That(mega.Cpu.ReadData(20), Is.EqualTo(0x01));
    }

    [Test(Description = "8.4: SBI \"will only operate on the specified bit\": SBI on OCF1A in TIFR1 (0x16) clears OCF1A and leaves TOV1 set")]
    public void SbiOnTifr1ClearsOnlyItsFlag()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0x00
            sts 0x89, r16
            ldi r16, 0x10
            sts 0x88, r16       ; OCR1A = 0x10
            ldi r16, 0x01
            sts 0x81, r16       ; clk/1, normal mode
        w:  sbis 0x16, 0        ; wait for TOV1
            rjmp w
            ldi r16, 0x00
            sts 0x81, r16       ; stop
            in r19, 0x16
            sbi 0x16, 1         ; OCF1A
            in r20, 0x16
            break");
        mega.RunToBreak(200000);
        Assert.That((mega.Cpu.ReadData(19) & 0x03, mega.Cpu.ReadData(20) & 0x03), Is.EqualTo((0x03, 0x01)));
    }

    [Test(Description = "13.2.2: \"Writing a logic one to PINxn toggles the value of PORTxn ... Note that the SBI instruction can be used " +
                        "to toggle one single bit in a port\": SBI on PINA0 with PINA reading 0x0F toggles PORTA0 only")]
    public void SbiOnPinToggleOneBit()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0xFF
            out 0x01, r16       ; DDRA
            ldi r16, 0x0F
            out 0x02, r16       ; PORTA
            nop
            in r19, 0x00        ; PINA
            sbi 0x00, 0
            in r20, 0x02
            break");
        mega.RunToBreak();
        Assert.That((mega.Cpu.ReadData(19), mega.Cpu.ReadData(20)), Is.EqualTo(((byte)0x0F, (byte)0x0E)));
    }

    [Test(Description = "8.4 and 33 notes 2 and 4: SBI, CBI, SBIS and SBIC reach 0x00-0x1F (GPIOR0 at 0x1E, PINA at 0x00); IN and OUT " +
                        "reach 0x00-0x3F (SREG at 0x3F, SPL at 0x3D); LD and ST reach the same registers at the I/O address plus 0x20")]
    public void InstructionsReachTheirIoRanges()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            sbi 0x1E, 7         ; GPIOR0 (0x3E)
            sbi 0x1E, 0
            cbi 0x1E, 0
            lds r17, 0x3E
            ldi r18, 0
            sbic 0x1E, 7
            ldi r18, 1
            sbis 0x1E, 0
            ori r18, 2
            ldi r16, 0x02       ; Z flag only
            out 0x3F, r16
            in r19, 0x3F
            lds r20, 0x5F
            ldi r16, 0x55
            sts 0x3E, r16
            in r21, 0x1E
            ldi r16, 0x01
            out 0x01, r16       ; DDRA0
            sbi 0x00, 0         ; PINA0 toggles PORTA0
            lds r22, 0x22
            break");
        mega.RunToBreak();
        var r = Enumerable.Range(17, 6).Select(i => mega.Cpu.ReadData((ushort)i)).ToArray();
        Assert.That(r, Is.EqualTo(new byte[] { 0x80, 0x03, 0x02, 0x02, 0x55, 0x01 }));
    }

    [Test(Description = "33 note 1: \"Reserved I/O memory addresses should never be written\", and nothing says what they read. The " +
                        "reading the project chose (docs/compat/index.md, Reserved bits): plain memory, read back as written")]
    public void ReservedAddressesArePlainMemory()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithAsm(@"
            ldi r16, 0xA5
            sts 0x1FF, r16
            sts 0x133, r16
            sts 0x67, r16
            out 0x09, r16       ; 0x29, reserved, by OUT
            lds r17, 0x1FF
            lds r18, 0x133
            lds r19, 0x67
            in r20, 0x09
            break");
        mega.RunToBreak();
        var r = Enumerable.Range(17, 4).Select(i => mega.Cpu.ReadData((ushort)i)).ToArray();
        Assert.That(r, Is.EqualTo(new byte[] { 0xA5, 0xA5, 0xA5, 0xA5 }));
    }
}
