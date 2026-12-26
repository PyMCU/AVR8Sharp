using AvrCpu = AVR8Sharp.Core.Cpu;
using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P (DS40002061B) chapters 27 and 28: how SPM addresses the flash (page size, the Z bits each operation uses,
/// the latched address), the fixed NRWW section, the lock bits SPM does not look at, and what software cannot change.
/// </summary>
[TestFixture]
public class M328BootLoaderSpmAddressingTests
{
	private const int SPMCSR = 0x57;
	private const ushort Break = 0x9598;
	// 4.1 ms at 16 MHz
	private const ulong OperationCycles = 65600;
	private AvrCpu _cpu = null!;
	private SelfProgrammingPeripheral _spm = null!;

	[SetUp]
	public void Build ()
	{
		_cpu = new AvrCpu (new ushort[0x4000], 2048);
		_spm = new SelfProgrammingPeripheral (_cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		for (var i = 0; i < 0x3f00; i++) _cpu.ProgramMemory[i] = 0x1111;
	}

	private void Run (string source, int at = 0x3f00)
	{
		new AsmProgram (source).Compile ().Program.CopyTo (_cpu.ProgBytes[(at * 2)..]);
		_cpu.Pc = (uint)at;
		_cpu.SleepLimit = ulong.MaxValue;
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 2_000_000; i++) {
			if (_cpu.ProgramMemory[_cpu.Pc] == Break) return;
			decoder.Decode (_cpu);
			_cpu.Tick ();
		}
		Assert.Fail ("no BREAK");
	}

	private static string Wait (int n) => $@"
	wait{n}:
		in r17, 0x37
		sbrc r17, 0
		rjmp wait{n}
	";

	// Erases the page Z addresses and waits; with RWWSRE at the end
	private static string Erase (int zh, int zl, int n) => $@"
		ldi r31, 0x{zh:X2}
		ldi r30, 0x{zl:X2}
		ldi r16, 0x03
		out 0x37, r16
		spm
	" + Wait (n);

	private static string WriteAndEnable (int zh, int zl, int n) => $@"
		ldi r31, 0x{zh:X2}
		ldi r30, 0x{zl:X2}
		ldi r16, 0x05
		out 0x37, r16
		spm
	" + Wait (n) + @"
		ldi r16, 0x11
		out 0x37, r16
		spm
	";

	// Loads R1:R0 = 0x5A00 | i at word i of the buffer, Z = 0x0100 + 2i, in the order given
	private static string Load (IEnumerable<int> order, int z0 = 0) => string.Concat (order.Select (i => $@"
		ldi r31, 0x01
		ldi r30, 0x{2 * i + z0:X2}
		ldi r16, 0x{i:X2}
		mov r0, r16
		ldi r16, 0x5a
		mov r1, r16
		ldi r16, 0x01
		out 0x37, r16
		spm
	"));

	[Test (Description = "27.1 note, Table 28-11: \"ATmega328P ... 64 words\" per page, \"PCWORD PC[5:0]\", \"PCPAGE PC[13:6]\"; Table 27-15: PCPAGE = Z14:Z7, PCWORD = Z6:Z1; 27.8 alternative 1, \"fill the buffer before a Page Erase\"")]
	public void A_Page_Is_64_Words_Addressed_By_Z14_To_Z1 ()
	{
		_spm.HighFuse = 0xd9; // BOOTSZ 00: a 2048-word boot section holds the 64 loads
		Run (Load (Enumerable.Range (0, 64)) + Erase (0x01, 0x00, 1) + WriteAndEnable (0x01, 0x00, 2) + "break", 0x3800);
		Assert.Multiple (() => {
			for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (0x5a00 | i), $"word {i}");
			Assert.That (_cpu.ProgramMemory[0x7f], Is.EqualTo (0x1111), "the page before");
			Assert.That (_cpu.ProgramMemory[0xc0], Is.EqualTo (0x1111), "the page after");
		});
	}

	[Test (Description = "27.8: \"The temporary page buffer can be accessed in a random sequence\"")]
	public void The_Buffer_Is_Loaded_In_Any_Order ()
	{
		var order = Enumerable.Range (0, 64).Select (i => (i * 37) % 64);
		_spm.HighFuse = 0xd9;
		Run (Erase (0x01, 0x00, 1) + Load (order) + WriteAndEnable (0x01, 0x00, 2) + "break", 0x3800);
		for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (0x5a00 | i), $"word {i}");
	}

	[Test (Description = "27.9.1 SPMEN: \"If only SPMEN is written, the following SPM instruction will store the value in R1:R0 in the temporary page buffer addressed by the Z-pointer. The LSB of the Z-pointer is ignored\"")]
	public void A_Page_Load_Ignores_Z0 ()
	{
		Run (Erase (0x01, 0x00, 1) + Load ([0, 5], z0: 1) + WriteAndEnable (0x01, 0x00, 2) + "break");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x5a00));
			Assert.That (_cpu.ProgramMemory[0x85], Is.EqualTo (0x5a05));
		});
	}

	[Test (Description = "27.8.1: \"The page address must be written to PCPAGE in the Z-register. Other bits in the Z-pointer will be ignored during this operation\"; Table 27-15 note: \"Z15: always ignored\"")]
	public void A_Page_Erase_Ignores_The_Other_Bits_Of_Z ()
	{
		// Z = 0x817F: Z15 set, PCPAGE (Z14:Z7) = 2, PCWORD and Z0 all ones
		Run (Erase (0x81, 0x7f, 1) + "ldi r16, 0x11\nout 0x37, r16\nspm\nbreak");
		Assert.Multiple (() => {
			for (var i = 0; i < 64; i++) Assert.That (_cpu.ProgramMemory[0x80 + i], Is.EqualTo (0xffff), $"word {i}");
			Assert.That (_cpu.ProgramMemory[0x7f], Is.EqualTo (0x1111));
			Assert.That (_cpu.ProgramMemory[0xc0], Is.EqualTo (0x1111));
		});
	}

	[Test (Description = "27.7: \"Once a programming operation is initiated, the address is latched and the Z-pointer can be used for other operations\"")]
	public void The_Page_Address_Is_Latched_When_The_Operation_Starts ()
	{
		Run (@"
			ldi r31, 0x01
			ldi r30, 0x00
			ldi r16, 0x03
			out 0x37, r16
			spm
			ldi r31, 0x02
			ldi r30, 0x00
		" + Wait (1) + "ldi r16, 0x11\nout 0x37, r16\nspm\nbreak");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0xffff), "the page addressed at the SPM is erased");
			Assert.That (_cpu.ProgramMemory[0x100], Is.EqualTo (0x1111), "the page Z points at afterwards is not");
		});
	}

	[TestCase (0xdf, Description = "BOOTSZ 11: 0x3800 belongs to the application section")]
	[TestCase (0xdd, Description = "BOOTSZ 10")]
	[TestCase (0xdb, Description = "BOOTSZ 01")]
	[TestCase (0xd9, Description = "BOOTSZ 00: 0x3800 is the start of the boot section")]
	[Description ("27.4: the RWW and NRWW sections are \"two fixed sections\"; Table 27-14: RWW 0x0000-0x37FF, NRWW 0x3800-0x3FFF; 27.4.1 \"The Boot Loader section is always located in the NRWW section\"; 27.4.2 the CPU is halted for an NRWW page, not for an RWW one")]
	public void The_Nrww_Section_Starts_At_0x3800_Whatever_Bootsz (int highFuse)
	{
		_spm.HighFuse = (byte)highFuse;
		Assert.That (_spm.BootStart, Is.GreaterThanOrEqualTo (0x3800u), "the boot section lies in the NRWW section");
		// 0x37C0: the last RWW page (byte 0x6F80); 0x3800: the first NRWW page (byte 0x7000)
		Run (@"
			ldi r31, 0x6f
			ldi r30, 0x80
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r21, 0x37
		" + Wait (1) + @"
			ldi r31, 0x70
			ldi r30, 0x00
			ldi r16, 0x03
			out 0x37, r16
			spm
			in r22, 0x37
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.EqualTo (0x43), "RWW page: the CPU runs on, RWWSB, PGERS and SPMEN set");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0x40), "NRWW page: the next instruction runs after the erase (RWWSB is left from the first)");
		});
	}

	[Test (Description = "27.8.3: \"Page Write to the NRWW section: The CPU is halted during the operation\"; 27.9.1 PGWRT: \"The CPU is halted during the entire Page Write operation if the NRWW section is addressed\"")]
	public void A_Page_Write_To_The_Nrww_Section_Halts_The_Cpu ()
	{
		for (var i = 0; i < 64; i++) _cpu.ProgramMemory[0x3800 + i] = 0xffff;
		Run (@"
			ldi r31, 0x70
			ldi r30, 0x00
			ldi r16, 0x34
			mov r0, r16
			ldi r16, 0x12
			mov r1, r16
			ldi r16, 0x01
			out 0x37, r16
			spm
			ldi r16, 0x05
			out 0x37, r16
			spm
			in r21, 0x37
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.Mmio.Data[21], Is.Zero, "the write is over when the next instruction runs");
			Assert.That (_cpu.ProgramMemory[0x3800], Is.EqualTo (0x1234));
			Assert.That (_cpu.Cycles, Is.GreaterThanOrEqualTo (OperationCycles));
		});
	}

	[Test (Description = "27.7: \"The only SPM operation that does not use the Z-pointer is Setting the Boot Loader Lock bits. The content of the Z-pointer is ignored\"; 27.9.1 BLBSET: \"The data in R1 and the address in the Z-pointer are ignored\"")]
	public void Setting_The_Lock_Bits_Ignores_Z_And_R1 ()
	{
		Run (@"
			ldi r31, 0x12
			ldi r30, 0x35
			ldi r16, 0xa5
			mov r1, r16
			ldi r16, 0xfb
			mov r0, r16
			ldi r16, 0x09
			out 0x37, r16
			spm
		" + Wait (1) + "break");
		Assert.That (_spm.LockBits, Is.EqualTo (0xfb), "BLB01 programmed, nothing else");
	}

	[Test (Description = "27.5: \"The general Write Lock (Lock Bit mode 2) does not control the programming of the Flash memory by SPM instruction. Similarly, the general Read/Write Lock (Lock Bit mode 1) does not control reading nor writing by LPM/SPM\"")]
	public void The_Memory_Lock_Bits_Leave_Spm_And_Lpm_Alone ()
	{
		_spm.LockBits = 0xfc; // LB2 and LB1 programmed: LB mode 3
		Run (Erase (0x01, 0x00, 1) + Load ([0]) + WriteAndEnable (0x01, 0x00, 2) + @"
			ldi r31, 0x01
			ldi r30, 0x00
			lpm r22, Z
			break");
		Assert.Multiple (() => {
			Assert.That (_cpu.ProgramMemory[0x80], Is.EqualTo (0x5a00), "SPM wrote");
			Assert.That (_cpu.Mmio.Data[22], Is.EqualTo (0x00), "LPM read the low byte");
		});
	}

	[Test (Description = "27.6: \"Note that the fuses cannot be changed by the MCU itself\": BLBSET with Z at a fuse address and R0 zero programs lock bits only")]
	public void Software_Cannot_Change_The_Fuses ()
	{
		Run (@"
			ldi r31, 0x00
			ldi r30, 0x00
			clr r0
			ldi r16, 0x09
			out 0x37, r16
			spm
		" + Wait (1) + @"
			ldi r30, 0x03
			ldi r16, 0x09
			out 0x37, r16
			spm
		" + Wait (2) + @"
			ldi r30, 0x02
			ldi r16, 0x09
			out 0x37, r16
			spm
		" + Wait (3) + "break");
		Assert.Multiple (() => {
			Assert.That (_spm.LowFuse, Is.EqualTo (0xff));
			Assert.That (_spm.HighFuse, Is.EqualTo (0xdf));
			Assert.That (_spm.ExtendedFuse, Is.EqualTo (0xfd));
			Assert.That (_spm.LockBits & 0x3f, Is.Zero, "the lock bits took R0");
		});
	}

	[Test (Description = "28.3: the signature \"can be read ... also when the device is locked\"; Table 28-10 ATmega328P 0x1E 0x95 0x0F")]
	public void The_Signature_Reads_With_Every_Lock_Bit_Programmed ()
	{
		_spm.LockBits = 0xc0;
		Run (@"
			ldi r16, 0x21
			ldi r31, 0
			ldi r30, 0
			out 0x37, r16
			lpm r2, Z
			ldi r30, 2
			out 0x37, r16
			lpm r3, Z
			ldi r30, 4
			out 0x37, r16
			lpm r4, Z
			break", at: 0);
		Assert.That (new[] { _cpu.Mmio.Data[2], _cpu.Mmio.Data[3], _cpu.Mmio.Data[4] }, Is.EqualTo (new byte[] { 0x1e, 0x95, 0x0f }));
	}

	[Test (Description = "27.9.1 SPMCSR: bit 6 RWWSB is read-only (R), initial value 0")]
	public void Rwwsb_Is_Read_Only ()
	{
		Run (@"
			ldi r16, 0x40
			out 0x37, r16
			in r21, 0x37
			break");
		Assert.That (_cpu.Mmio.Data[21], Is.Zero);
	}
}
