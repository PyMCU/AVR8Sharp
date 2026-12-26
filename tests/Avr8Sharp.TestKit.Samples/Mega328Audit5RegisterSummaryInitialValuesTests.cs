using System.Text;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapter 36, the register summary, against each register's own description: the "Initial
/// Value" row of every register, read by firmware (IN for data addresses 0x20 to 0x5F, LDS above) at power-on and
/// after an external reset (the host's Reset, the RESET pin), a watchdog system reset (firmware lets the watchdog run
/// out) and a brown-out reset, with the registers left dirty by firmware before each reset. Bits a description gives
/// as X or N/A are not compared (EEAR, SPDR, PINB, PINC6:0, PIND, ACO, EEPE, EEPM at power-on); the MCUSR flags and
/// WDRF's hold on WDE follow 11.9.1 and 11.9.2.
/// </summary>
[TestFixture]
public class Mega328Audit5RegisterSummaryInitialValuesTests
{
    private const ushort Dump = 0x0400;   // a register at data address a is dumped to Dump + a
    private const ushort Mode = 0x0300;   // 0: dump and stop; 1: dirty, run the watchdog out; 2: dirty and stop

    // Every address the summary names a register at, from (0xC6) UDR0 down to 0x03 (0x23) PINB
    private static readonly ushort[] Registers =
    [
        0xC6, 0xC5, 0xC4, 0xC2, 0xC1, 0xC0, 0xBD, 0xBC, 0xBB, 0xBA, 0xB9, 0xB8, 0xB6, 0xB4, 0xB3, 0xB2, 0xB1, 0xB0,
        0x8B, 0x8A, 0x89, 0x88, 0x87, 0x86, 0x85, 0x84, 0x82, 0x81, 0x80, 0x7F, 0x7E, 0x7C, 0x7B, 0x7A, 0x79, 0x78,
        0x70, 0x6F, 0x6E, 0x6D, 0x6C, 0x6B, 0x69, 0x68, 0x66, 0x64, 0x61, 0x60, 0x5F, 0x5E, 0x5D, 0x57, 0x55, 0x54,
        0x53, 0x50, 0x4E, 0x4D, 0x4C, 0x4B, 0x4A, 0x48, 0x47, 0x46, 0x45, 0x44, 0x43, 0x42, 0x41, 0x40, 0x3F, 0x3E,
        0x3D, 0x3C, 0x3B, 0x37, 0x36, 0x35, 0x2B, 0x2A, 0x29, 0x28, 0x27, 0x26, 0x25, 0x24, 0x23,
    ];

    // What firmware writes before a reset: a value away from the initial one. Left out here and set below: SP, SREG,
    // WDTCSR, MCUSR, CLKPR, MCUCR, SMCR, SPMCSR, EECR (timed sequences or a run they would stop), the PINx (toggles) and
    // TWDR, which takes no write while TWINT is low (22.9.2 TWWC): its 0xFF is read without a dirt
    private static readonly Dictionary<ushort, byte> Dirt = new()
    {
        [0xC6] = 0x55, [0xC5] = 0x0F, [0xC4] = 0xFF, [0xC2] = 0x00, [0xC1] = 0xFF, [0xC0] = 0x03,
        [0xBD] = 0xFF, [0xBC] = 0x44, [0xBA] = 0x01, [0xB9] = 0x03, [0xB8] = 0xFF,
        [0xB6] = 0x20, [0xB4] = 0xFF, [0xB3] = 0xFF, [0xB2] = 0xFF, [0xB1] = 0x07, [0xB0] = 0xF3,
        [0x8B] = 0xFF, [0x8A] = 0xFF, [0x89] = 0xFF, [0x88] = 0xFF, [0x87] = 0xFF, [0x86] = 0xFF,
        [0x85] = 0xFF, [0x84] = 0xFF, [0x81] = 0xDF, [0x80] = 0xF3, [0x7F] = 0xFF, [0x7E] = 0xFF,
        [0x7C] = 0xFF, [0x7B] = 0xFF, [0x7A] = 0xEF, [0x70] = 0xFF, [0x6F] = 0xFF, [0x6E] = 0xFF,
        [0x6D] = 0xFF, [0x6C] = 0xFF, [0x6B] = 0xFF, [0x69] = 0xFF, [0x68] = 0xFF, [0x66] = 0x00,
        [0x4C] = 0x50, [0x4D] = 0x01, [0x4E] = 0xA5, [0x50] = 0x8F, [0x4B] = 0xFF, [0x4A] = 0xFF,
        [0x48] = 0xFF, [0x47] = 0xFF, [0x46] = 0xFF, [0x45] = 0x07, [0x44] = 0xF3, [0x43] = 0x83,
        [0x42] = 0x03, [0x41] = 0xFF, [0x40] = 0xFF, [0x3E] = 0xFF, [0x3D] = 0x03, [0x2B] = 0xFF,
        [0x2A] = 0xFF, [0x28] = 0x7F, [0x27] = 0x7F, [0x25] = 0xFF, [0x24] = 0xFF,
        [0x64] = 0xEF,   // PRR, written last
    };

    private static string Write(ushort a, string reg) => a < 0x60 ? $"out 0x{a - 0x20:X2}, {reg}" : $"sts 0x{a:X4}, {reg}";

    private static string Firmware()
    {
        var s = new StringBuilder();
        // The dump comes first: after any reset the registers are read before anything else runs
        foreach (var a in Registers)
            s.AppendLine(a < 0x60 ? $"in r16, 0x{a - 0x20:X2}" : $"lds r16, 0x{a:X4}").AppendLine($"sts 0x{Dump + a:X4}, r16");
        s.AppendLine($"lds r20, 0x{Mode:X4}").AppendLine("clr r16").AppendLine($"sts 0x{Mode:X4}, r16");
        s.AppendLine("tst r20").AppendLine("brne dirty").AppendLine("break");
        s.AppendLine("dirty:");
        foreach (var (a, v) in Dirt) s.AppendLine($"ldi r16, 0x{v:X2}").AppendLine(Write(a, "r16"));
        s.AppendLine(@"
            ldi r16, 0x80
            sts 0x61, r16       ; CLKPR: CLKPCE, then CLKPS = 0001 (divide by 2)
            ldi r16, 0x01
            sts 0x61, r16
            ldi r16, 0x01
            out 0x35, r16       ; MCUCR: IVCE, then IVSEL with PUD
            ldi r16, 0x12
            out 0x35, r16
            ldi r16, 0x0E
            out 0x33, r16       ; SMCR: SM2:0 = 111, no SE
            ldi r16, 0x80
            out 0x37, r16       ; SPMCSR: SPMIE
            ldi r16, 0x38
            out 0x1F, r16       ; EECR: EEPM1:0 = 11, EERIE; no write started
            clr r16
            out 0x34, r16       ; MCUSR: every flag cleared, so the next reset's flag stands alone
            ldi r16, 0x7F
            out 0x3F, r16       ; SREG: every flag but I
            ldi r16, 0x34
            out 0x3D, r16       ; SP = 0x0234
            ldi r16, 0x02
            out 0x3E, r16
            ldi r16, 0x18       ; WDTCSR: WDCE | WDE opens the change
            ldi r17, 0x47       ; interrupt mode, 2 s (I is clear: no interrupt)
            cpi r20, 1
            brne write
            ldi r17, 0x08       ; system reset mode, 16 ms
        write:
            sts 0x60, r16
            sts 0x60, r17
            cpi r20, 1
            breq wait
            break
        wait:
            rjmp wait");
        return s.ToString();
    }

    public enum ResetKind { External, Watchdog, BrownOut }

    // The description's initial value and the bits it decides (X and N/A bits are out of the mask)
    private static (byte Value, byte Mask) Initial(ushort a, byte mcusr, bool powerOn, byte calibration) => a switch
    {
        0x5E => (0x08, 0xFF),                      // SPH: RAMEND (7.5.1)
        0x5D => (0xFF, 0xFF),                      // SPL: RAMEND
        0xB9 => (0xF8, 0xFF),                      // TWSR: 1 1 1 1 1 0 0 0
        0xBA => (0xFE, 0xFF),                      // TWAR: 1 1 1 1 1 1 1 0
        0xBB => (0xFF, 0xFF),                      // TWDR: 1 1 1 1 1 1 1 1
        0xC0 => (0x20, 0xFF),                      // UCSR0A: UDRE0 "is set after a reset"
        0xC2 => (0x06, 0xFF),                      // UCSR0C: UCSZ01:0
        0x66 => (calibration, 0xFF),               // OSCCAL: Device Specific Calibration Value
        0x54 => (mcusr, 0xFF),                     // MCUSR: See Bit Description
        // WDTCSR: WDE is X, "always set when WDRF is set"
        0x60 => ((mcusr & 0x08) != 0 ? (byte)0x08 : (byte)0x00, (mcusr & 0x08) != 0 ? (byte)0xFF : (byte)0xF7),
        0x42 => (0x00, 0xFC),                      // EEARH: bits 15:10 read zero; EEAR is undefined
        0x41 => (0x00, 0x00),                      // EEARL: X
        // EECR: EEPM1:0 X and EEPE X; "During reset, the EEPMn bits will be reset to 0b00 unless the EEPROM is busy"
        0x3F => (0x00, powerOn ? (byte)0xCD : (byte)0xFD),
        0x4E => (0x00, 0x00),                      // SPDR: X, Undefined
        0x50 => (0x00, 0xDF),                      // ACSR: ACO N/A
        0x23 or 0x29 => (0x00, 0x00),              // PINB, PIND: N/A
        0x26 => (0x00, 0x80),                      // PINC: bit 7 0, PINC6:0 N/A
        _ => (0x00, 0xFF),
    };

    private static List<string> Compare(ArduinoUnoSimulation uno, byte mcusr, bool powerOn)
    {
        var failures = new List<string>();
        var calibration = uno.SelfProgramming.SignatureRow[1];
        foreach (var a in Registers)
        {
            var (value, mask) = Initial(a, mcusr, powerOn, calibration);
            var read = uno.Data[Dump + a];
            if ((read & mask) != (value & mask))
                failures.Add($"0x{a:X2}: read 0x{read:X2}, initial 0x{value:X2} under mask 0x{mask:X2}");
        }
        return failures;
    }

    private static ArduinoUnoSimulation Uno(byte mode)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(Firmware());
        uno.Data[Mode] = mode;
        return uno;
    }

    [Test(Description = "36 and each register's description: the Initial Value row at power-on; 11.9.1 \"PORF: This bit is set if a " +
                        "Power-on Reset occurs\"; 9.12.1 \"A pre-programmed calibration value is automatically written to this register " +
                        "during chip reset\"; 9.12.2 \"If CKDIV8 is unprogrammed, the CLKPS bits will be reset to 0000\" (the Uno's fuses)")]
    public void At_Power_On_Every_Register_Reads_Its_Initial_Value()
    {
        var uno = Uno(0);
        uno.RunToBreak();
        var failures = Compare(uno, 0x01, powerOn: true);
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [TestCase(ResetKind.External, (byte)0x02)]
    [TestCase(ResetKind.Watchdog, (byte)0x08)]
    [TestCase(ResetKind.BrownOut, (byte)0x04)]
    [Description("36 and each register's description: the Initial Value row after a reset, firmware having left every register " +
                 "away from it and MCUSR cleared; 11.9.1 \"EXTRF: This bit is set if an External Reset occurs\", \"WDRF: This bit is " +
                 "set if a Watchdog System Reset occurs\", \"BORF: This bit is set if a Brown-out Reset occurs\"; 11.9.2 \"WDE is " +
                 "overridden by WDRF in MCUSR. This means that WDE is always set when WDRF is set\"; 8.6.3 \"During reset, the EEPMn " +
                 "bits will be reset to 0b00 unless the EEPROM is busy programming\"")]
    public void After_Each_Reset_Every_Register_Reads_Its_Initial_Value(ResetKind kind, byte mcusr)
    {
        var uno = Uno(kind == ResetKind.Watchdog ? (byte)1 : (byte)2);
        if (kind == ResetKind.Watchdog)
        {
            // The first pass dirties and lets the watchdog run out; the reset's pass dumps and stops
            uno.RunToBreak(2_000_000);
        }
        else
        {
            uno.RunToBreak();
            Assert.That(uno.Data[0x61], Is.EqualTo(0x01), "precondition: firmware left CLKPR at 0x01");
            Assert.That(uno.Data[0x55], Is.EqualTo(0x12), "precondition: firmware left IVSEL and PUD set");
            Assert.That(new[] { uno.Data[0xC2], uno.Data[0xBA], uno.Data[0x66], uno.Data[0x3F], uno.Data[0x54], uno.Data[0x60], uno.Data[0x5F], uno.Data[0x5E] },
                Is.EqualTo(new byte[] { 0x00, 0x01, 0x00, 0x38, 0x00, 0x47, 0x7F, 0x02 }),
                "precondition: UCSR0C, TWAR, OSCCAL, EECR, MCUSR, WDTCSR, SREG and SPH away from their initial values");
            if (kind == ResetKind.External) uno.Reset();
            else uno.Watchdog.BrownOutReset();
            uno.RunToBreak();
        }
        Assert.That(uno.Data[Mode], Is.Zero, "precondition: the dump ran after the reset");
        var failures = Compare(uno, mcusr, powerOn: false);
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    [Test(Description = "11.9.1: \"PORF: This bit is set if a Power-on Reset occurs. The bit is reset only by writing a logic zero to " +
                        "the flag\"; EXTRF, BORF and WDRF are \"reset by a Power-on Reset, or by writing a logic zero to the flag\": " +
                        "flags left standing accumulate over an external, a brown-out and a watchdog reset; WDE reads one with WDRF")]
    public void The_Reset_Flags_Accumulate_Until_Written_Zero()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            in r16, 0x34
            lds r17, 0x60
            sts 0x0300, r16
            sts 0x0301, r17
            break
            ldi r16, 0x18
            sts 0x60, r16
            ldi r16, 0x08
            sts 0x60, r16       ; system reset mode, 16 ms
        wait:
            rjmp wait");
        uno.RunToBreak();
        var atPowerOn = uno.Data[0x0300];
        uno.Reset();
        uno.RunToBreak();
        var afterExternal = uno.Data[0x0300];
        uno.Watchdog.BrownOutReset();
        uno.RunToBreak();
        var afterBrownOut = uno.Data[0x0300];
        // Past the break: arm the watchdog and wait for its reset, which runs the dump again
        uno.Cpu.Pc += 1;
        uno.RunToBreak(2_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(atPowerOn, Is.EqualTo(0x01), "power-on: PORF");
            Assert.That(afterExternal, Is.EqualTo(0x03), "external: PORF | EXTRF");
            Assert.That(afterBrownOut, Is.EqualTo(0x07), "brown-out: PORF | EXTRF | BORF");
            Assert.That(uno.Data[0x0300], Is.EqualTo(0x0F), "watchdog: every flag");
            Assert.That(uno.Data[0x0301], Is.EqualTo(0x08), "WDTCSR: WDE with WDRF");
        });
    }

    [Test(Description = "9.12.2: \"If CKDIV8 is programmed, CLKPS bits are reset to 0011, giving a division factor of 8 at start up\": " +
                        "CLKPR reads 0x03 at power-on and after an external reset that follows a firmware write of 0x00")]
    public void With_Ckdiv8_Programmed_Clkpr_Resets_To_0011()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0x7F;
        uno.Reset();
        uno.WithAsm(@"
            lds r16, 0x61
            sts 0x0300, r16
            ldi r16, 0x80
            sts 0x61, r16
            clr r16
            sts 0x61, r16
            lds r16, 0x61
            sts 0x0301, r16
            break");
        uno.RunToBreak();
        var atStart = uno.Data[0x0300];
        var written = uno.Data[0x0301];
        uno.Reset();
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(atStart, Is.EqualTo(0x03), "at start");
            Assert.That(written, Is.Zero, "precondition: firmware wrote CLKPS = 0000");
            Assert.That(uno.Data[0x0300], Is.EqualTo(0x03), "after the reset");
        });
    }
}
