using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Regression tests for issue #19: XCH, LAC, LAS and LAT are XMEGA (AVRxm) instructions.
/// The AVR Instruction Set Manual (DS40002198, tables 6-63/64/65/124) charges them two
/// cycles on AVRxm and lists them N/A on every other core, so a classic core (the
/// ATmega328P / ATmega2560 presets) must refuse them instead of executing them silently.
/// </summary>
[TestFixture]
public class CoreInstructionSet : AvrTestBase
{
    protected override int FlashByteCount => 0x1000;

    private static readonly (string Mnemonic, string Source)[] XmegaOnly =
    [
        ("XCH", "xch Z, r21"),
        ("LAC", "lac Z, r19"),
        ("LAS", "las Z, r17"),
        ("LAT", "lat Z, r0"),
    ];

    private static readonly (string Mnemonic, string Source)[] NeedsRampzOrEind =
    [
        ("ELPM", "elpm"),
        ("ELPM", "elpm r5, Z"),
        ("ELPM", "elpm r6, Z+"),
        ("EIJMP", "eijmp"),
        ("EICALL", "eicall"),
    ];

    private static readonly IInstructionDecoder[] Decoders = [new SwitchDecoder(), new LutDecoder(), new NativeLutDecoder()];

    [TestCaseSource(nameof(NeedsRampzOrEind))]
    [Description("A part of 64 KB or less has neither RAMPZ nor EIND (DS40002198, 2.2 and 2.3): every decoder refuses the instruction and changes nothing")]
    public void Small_Part_Refuses_Elpm_Eijmp_And_Eicall((string Mnemonic, string Source) instruction)
    {
        LoadProgram([instruction.Source]);
        Cpu.Mmio.DataView.SetUint16(Z, 0x10, true);
        var sp = Cpu.Sp;

        foreach (var decoder in Decoders)
        {
            var ex = Assert.Throws<AvrUnsupportedInstructionException>(() => decoder.Decode(Cpu), decoder.GetType().Name);
            Assert.Multiple(() =>
            {
                Assert.That(ex.Mnemonic, Is.EqualTo(instruction.Mnemonic));
                Assert.That(ex.Opcode, Is.EqualTo(Cpu.ProgramMemory[0]));
                Assert.That(ex.Message, Does.Contain(instruction.Mnemonic).And.Contain("flash").And.Not.Contain("XMEGA"));
                Assert.That(Cpu.Pc, Is.Zero);
                Assert.That(Cpu.Sp, Is.EqualTo(sp));
                Assert.That(Cpu.Mmio.DataView.GetUint16(Z, true), Is.EqualTo(0x10));
            });
        }
    }

    private static readonly string[] Multiplications =
        ["mul r16, r17", "muls r16, r17", "mulsu r16, r17", "fmul r16, r17", "fmuls r16, r17", "fmulsu r16, r17"];

    [TestCaseSource(nameof(Multiplications))]
    [Description("A core without the hardware multiplier (the ATtinies) does nothing on a multiplication opcode: measured on the chips, see Cpu.HasMultiplier")]
    public void Core_Without_Multiplier_Takes_A_Multiplication_As_A_Nop(string source)
    {
        LoadProgram([source]);
        Cpu.HasMultiplier = false;

        foreach (var decoder in Decoders)
        {
            Cpu.Reset();
            Cpu.Mmio.Data[16] = 0x92;
            Cpu.Mmio.Data[17] = 0x0b;
            Cpu.Mmio.Data[0] = 0x55;
            Cpu.Mmio.Data[1] = 0xaa;
            Cpu.Mmio.WriteData(95, 0x1f);
            var cycles = Cpu.Cycles;

            decoder.Decode(Cpu);

            Assert.Multiple(() =>
            {
                Assert.That(Cpu.Mmio.DataView.GetUint16(0, true), Is.EqualTo(0xaa55), $"R1:R0, {decoder.GetType().Name}");
                Assert.That(Cpu.Sreg, Is.EqualTo(0x1f), "SREG");
                Assert.That(Cpu.Pc, Is.EqualTo(1));
                Assert.That(Cpu.Cycles - cycles, Is.EqualTo(1UL), "one cycle, as a NOP");
            });
        }
    }

    [Test(Description = "A core with the multiplier multiplies, as before")]
    public void Core_With_Multiplier_Multiplies()
    {
        LoadProgram(["mul r16, r17"]);
        Assert.That(Cpu.HasMultiplier, Is.True, "the default");
        Cpu.Mmio.Data[16] = 0x92;
        Cpu.Mmio.Data[17] = 0x0b;
        var cycles = Cpu.Cycles;

        new SwitchDecoder().Decode(Cpu);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.DataView.GetUint16(0, true), Is.EqualTo(0x92 * 0x0b));
            Assert.That(Cpu.Cycles - cycles, Is.EqualTo(2UL));
        });
    }

    [TestCase(10, 0x03)]
    [TestCase(8, 0x00)]
    [TestCase(16, 0xff)]
    [Description("The bits of SPH a chip does not have read as zero: SP9 and SP8 only on the ATtiny25/45/85 and ATtiny24/44/84, no SPH on the ATtiny13")]
    public void Stack_Pointer_Has_The_Bits_Of_The_Chip(int bits, int sph)
    {
        LoadProgram(["ldi r16, 0xff", "out 0x3e, r16", "in r17, 0x3e"]);
        Cpu.StackPointerBits = bits;
        var decoder = new NativeLutDecoder();

        for (var i = 0; i < 3; i++) decoder.Decode(Cpu);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[17], Is.EqualTo(sph));
            Assert.That(Cpu.Sp >> 8, Is.EqualTo(sph));
        });
    }

    [Test(Description = "A 128 KB part has RAMPZ but a 16-bit PC and no EIND: ELPM runs, EIJMP and EICALL are refused")]
    public void A_128K_Part_Has_Elpm_But_Neither_Eijmp_Nor_Eicall()
    {
        foreach (var decoder in Decoders)
        {
            Cpu = new AVR8Sharp.Core.Cpu(new ushort[0x10000]);
            LoadProgram(["elpm r5, Z", "eijmp"]);
            Cpu.Mmio.DataView.SetUint16(Z, 0, true);
            decoder.Decode(Cpu);
            Assert.That(Cpu.Mmio.Data[5], Is.EqualTo(Cpu.ProgBytes[0]), decoder.GetType().Name);
            Assert.Throws<AvrUnsupportedInstructionException>(() => decoder.Decode(Cpu), decoder.GetType().Name);

            Cpu = new AVR8Sharp.Core.Cpu(new ushort[0x10000]);
            LoadProgram(["eicall"]);
            var sp = Cpu.Sp;
            Assert.Throws<AvrUnsupportedInstructionException>(() => decoder.Decode(Cpu), decoder.GetType().Name);
            Assert.That(Cpu.Sp, Is.EqualTo(sp), decoder.GetType().Name);
        }
    }

    [Test(Description = "A Cpu models the classic core unless told otherwise")]
    public void Default_Core_Is_Classic()
    {
        Assert.That(Cpu.Core, Is.EqualTo(AvrCore.Classic));
    }

    [TestCaseSource(nameof(XmegaOnly))]
    [Description("On the classic core the opcode is undefined: the emulator stops and names the instruction (issue #19)")]
    public void Classic_Core_Refuses_The_Instruction((string Mnemonic, string Source) instruction)
    {
        LoadProgram(["nop", instruction.Source]);
        Cpu.Mmio.DataView.SetUint16(Z, 0x100, true);
        Cpu.Mmio.Data[0x100] = 0x5a;
        var decoder = new NativeLutDecoder();
        decoder.Decode(Cpu); // the NOP, so the failing PC is not trivially 0

        var ex = Assert.Throws<AvrUnsupportedInstructionException>(() => decoder.Decode(Cpu));

        Assert.Multiple(() =>
        {
            Assert.That(ex.Mnemonic, Is.EqualTo(instruction.Mnemonic));
            Assert.That(ex.Pc, Is.EqualTo(1));
            Assert.That(ex.Opcode, Is.EqualTo(Cpu.ProgramMemory[1]));
            Assert.That(ex.Core, Is.EqualTo(AvrCore.Classic));
            Assert.That(ex.Message, Does.Contain(instruction.Mnemonic).And.Contain("XMEGA"));
            Assert.That(Cpu.Mmio.Data[0x100], Is.EqualTo(0x5a), "data space is untouched");
        });
    }

    [TestCaseSource(nameof(XmegaOnly))]
    [Description("Every decoder refuses it, not only the switch decoder")]
    public void All_Decoders_Refuse_The_Instruction_On_The_Classic_Core((string Mnemonic, string Source) instruction)
    {
        LoadProgram([instruction.Source]);
        Cpu.Mmio.DataView.SetUint16(Z, 0x100, true);

        Assert.Multiple(() =>
        {
            Assert.Throws<AvrUnsupportedInstructionException>(() => new SwitchDecoder().Decode(Cpu), "SwitchDecoder");
            Assert.Throws<AvrUnsupportedInstructionException>(() => new LutDecoder().Decode(Cpu), "LutDecoder");
            Assert.Throws<AvrUnsupportedInstructionException>(() => new NativeLutDecoder().Decode(Cpu), "NativeLutDecoder");
        });
    }

    [TestCaseSource(nameof(XmegaOnly))]
    [Description("On the XMEGA core the instruction executes and costs 2 cycles (DS40002198, AVRxm column)")]
    public void Xmega_Core_Charges_Two_Cycles((string Mnemonic, string Source) instruction)
    {
        LoadProgram([instruction.Source]);
        Cpu.Core = AvrCore.Xmega;
        Cpu.Mmio.DataView.SetUint16(Z, 0x100, true);

        new NativeLutDecoder().Decode(Cpu);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Cycles, Is.EqualTo(2));
            Assert.That(Cpu.Pc, Is.EqualTo(1));
        });
    }

    [Test(Description = "XCH on the XMEGA core swaps the register with the byte at Z")]
    public void Xmega_Core_Executes_XCH()
    {
        LoadProgram(["xch Z, r21"]);
        Cpu.Core = AvrCore.Xmega;
        Cpu.Mmio.Data[R21] = 0xa1;
        Cpu.Mmio.DataView.SetUint16(Z, 0x100, true);
        Cpu.Mmio.Data[0x100] = 0xb9;

        new NativeLutDecoder().Decode(Cpu);

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.Mmio.Data[R21], Is.EqualTo(0xb9));
            Assert.That(Cpu.Mmio.Data[0x100], Is.EqualTo(0xa1));
            Assert.That(Cpu.Cycles, Is.EqualTo(2));
        });
    }

    private void LoadProgram(string[] instructions)
    {
        var code = string.Join("\n", instructions);
        var assembler = new AVR8Sharp.Core.Utils.AvrAssembler();
        var program = assembler.Assemble(code);
        if (assembler.Errors.Count > 0)
            throw new Exception(string.Join("\n", assembler.Errors));
        Cpu.LoadProgram(program);
    }
}
