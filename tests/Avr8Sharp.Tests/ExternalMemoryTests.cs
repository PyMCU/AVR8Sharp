using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The external memory interface, checked against the chapters "External Memory Interface" and "SRAM Data
/// Memory" of the ATmega640/1280/1281/2560/2561 datasheet, on a CPU with the data space of the ATmega2560.
/// </summary>
[TestFixture (typeof (SwitchDecoder))]
[TestFixture (typeof (LutDecoder))]
[TestFixture (typeof (NativeLutDecoder))]
public class ExternalMemoryTests<TDecoder> : AvrTestBase where TDecoder : struct, IInstructionDecoder
{
	const int XMCRA = 0x74;
	const int XMCRB = 0x75;
	const int PINC = 0x26;
	const int DDRC = 0x27;
	const int PORTC = 0x28;
	const int DDRA = 0x21;
	const int PORTA = 0x22;
	const int SRE = 1 << 7;
	const int XMBK = 1 << 7;
	const int XMM1 = 1 << 1;
	const int InternalAddress = 0x2000;

	// The program the cycle tests run one instruction of: the address words of LDS and STS are patched
	const int Lds = 0, Sts = 2, LdX = 4, StX = 5, LddY = 6, StdY = 7;
	static readonly string[] Accesses = [
		"lds r16, 0x2200",
		"sts 0x2200, r16",
		"ld r16, X",
		"st X, r16",
		"ldd r16, Y+1",
		"std Y+1, r16",
	];

	// Table 9-2: the first address of the upper sector for SRL2:0 = 0..7
	static readonly int[] UpperSectorStart = [0x2200, 0x2200, 0x4000, 0x6000, 0x8000, 0xa000, 0xc000, 0xe000];

	private TDecoder _decoder;
	private GpioPort _portA = null!;
	private GpioPort _portC = null!;
	private GpioPort _portG = null!;
	private ExternalMemoryPeripheral _xmem = null!;

	// 8 KB SRAM and the extended I/O space: the data array ends at 0x21FF, as on the chip
	protected override ushort SramByteCount => 0x2100;

	// 256 KB of flash: a 22-bit program counter, three bytes of return address, as on the ATmega2560
	protected override int FlashByteCount => 0x40000;

	protected override void SetupPeripherals ()
	{
		_decoder = new TDecoder ();
		_portA = new GpioPort (Cpu, GpioPort.Mega2560PortAConfig);
		_portC = new GpioPort (Cpu, GpioPort.Mega2560PortCConfig);
		_portG = new GpioPort (Cpu, GpioPort.Mega2560PortGConfig);
		_xmem = new ExternalMemoryPeripheral (Cpu, ExternalMemoryPeripheral.Atmega2560Config);
	}

	private void Load (params string[] instructions)
	{
		var assembler = new AVR8Sharp.Core.Utils.AvrAssembler ();
		var program = assembler.Assemble (string.Join ("\n", instructions));
		if (assembler.Errors.Count > 0) throw new Exception (string.Join ("\n", assembler.Errors));
		Cpu.LoadProgram (program);
	}

	private void RunInstructions (int count)
	{
		for (var i = 0; i < count; i++) _decoder.Decode (Cpu);
	}

	// The cycles of the access at pc with its data address at address
	private ulong CyclesOf (int pc, int address)
	{
		Cpu.ProgramMemory[Lds + 1] = Cpu.ProgramMemory[Sts + 1] = (ushort)address;
		Cpu.Mmio.DataView.SetUint16 (26, (ushort)address, true);
		Cpu.Mmio.DataView.SetUint16 (28, (ushort)(address - 1), true);
		Cpu.Pc = (uint)pc;
		Cpu.Cycles = 0;
		_decoder.Decode (Cpu);
		return Cpu.Cycles;
	}

	[Test (Description = "\"Accessing external SRAM takes one additional clock cycle per byte compared to access of the internal SRAM\"")]
	public void AnAccessWithoutWaitStatesTakesOneMoreCycle ()
	{
		Load (Accesses);
		Cpu.WriteData (XMCRA, SRE);
		Assert.Multiple (() => {
			Assert.That (CyclesOf (Lds, 0x2200), Is.EqualTo (3));
			Assert.That (CyclesOf (Sts, 0x2200), Is.EqualTo (3));
			Assert.That (CyclesOf (LdX, 0x2200), Is.EqualTo (3));
			Assert.That (CyclesOf (StX, 0x2200), Is.EqualTo (3));
			Assert.That (CyclesOf (Lds, InternalAddress), Is.EqualTo (2));
			Assert.That (CyclesOf (StX, InternalAddress), Is.EqualTo (2));
		});
	}

	[Test (Description = "\"one-byte external access takes two, three, or four additional clock cycles for one, two, and three wait-states respectively\"")]
	public void WaitStatesAddTwoThreeOrFourCycles ()
	{
		Load (Accesses);
		Assert.Multiple (() => {
			for (var srw = 0; srw < 4; srw++) {
				// SRL2:0 = 0: the whole external space is the upper sector, timed by SRW11:10
				Cpu.WriteData (XMCRA, (byte)(SRE | srw << 2));
				Assert.That (CyclesOf (Sts, 0x8000), Is.EqualTo (2 + 1 + srw), $"STS, SRW11:10 = {srw}");
				Assert.That (CyclesOf (Lds, 0xffff), Is.EqualTo (2 + 1 + srw), $"LDS, SRW11:10 = {srw}");
			}
		});
	}

	[Test (Description = "Every sector limit of Table 9-2 and every wait-state setting of Table 9-3, for LDS, STS, LD, ST, LDD and STD")]
	public void EverySectorAndWaitStateSetting ()
	{
		Load (Accesses);
		int[] instructions = [Lds, Sts, LdX, StX, LddY, StdY];
		var internalCycles = instructions.Select (pc => CyclesOf (pc, InternalAddress)).ToArray ();
		Assert.Multiple (() => {
			for (var srl = 0; srl < 8; srl++)
			for (var lower = 0; lower < 4; lower++)
			for (var upper = 0; upper < 4; upper++) {
				Cpu.WriteData (XMCRA, (byte)(SRE | srl << 4 | upper << 2 | lower));
				var limit = UpperSectorStart[srl];
				foreach (var address in new[] { 0x2200, limit - 1, limit, 0xffff }) {
					if (address < 0x2200) continue;
					var extra = 1 + (address < limit ? lower : upper);
					for (var i = 0; i < instructions.Length; i++) {
						Assert.That (CyclesOf (instructions[i], address), Is.EqualTo (internalCycles[i] + (ulong)extra),
							$"{Accesses[i]} at 0x{address:X4}, SRL {srl}, SRW0 {lower}, SRW1 {upper}");
					}
				}
			}
		});
	}

	[Test (Description = "\"the external data SRAM is accessed using the same instructions as for the internal data memory access\"")]
	public void LoadsAndStoresReachTheExternalMemory ()
	{
		Load (
			"ldi r16, 0x80", "sts 0x74, r16",
			"ldi r16, 0x5a", "sts 0x2200, r16",
			"ldi r26, 0xff", "ldi r27, 0xff", "ldi r17, 0xa5", "st X, r17",
			"lds r18, 0x8000",
			"ld r19, -X"
		);
		_xmem.Memory[0x8000] = 0x33;
		_xmem.Memory[0xfffe] = 0x44;
		RunInstructions (10);
		Assert.Multiple (() => {
			Assert.That (_xmem.Memory[0x2200], Is.EqualTo (0x5a));
			Assert.That (_xmem.Memory[0xffff], Is.EqualTo (0xa5));
			Assert.That (Cpu.Mmio.Data[18], Is.EqualTo (0x33));
			Assert.That (Cpu.Mmio.Data[19], Is.EqualTo (0x44));
			Assert.That (Cpu.Mmio.Data.Length, Is.EqualTo (0x2200), "the data array keeps its size");
		});
	}

	[Test (Description = "The datasheet's example of \"Using all 64Kbytes Locations of External Memory\": XMM1 releases PC7:6, PORTC drives them low, and 0x4001 reaches bus address 0x0001")]
	public void XmmReachesTheMemoryUnderTheInternalRam ()
	{
		Load (
			"ldi r16, 0x80", "sts 0x74, r16",
			// the assembly code example, OFFSET = 0x4000
			"ldi r16, 0xff", "out 0x07, r16",
			"ldi r16, 0x00", "out 0x08, r16",
			"ldi r16, 2", "sts 0x75, r16",
			"ldi r16, 0xaa", "sts 0x4001, r16",
			"ldi r16, 0", "sts 0x75, r16",
			"ldi r16, 0x55", "sts 0x4001, r16"
		);
		RunInstructions (14);
		Assert.Multiple (() => {
			Assert.That (_xmem.Memory[0x0001], Is.EqualTo (0xaa));
			Assert.That (_xmem.Memory[0x4001], Is.EqualTo (0x55));
		});
	}

	[Test (Description = "Released port C pins are normal port pins: the address lines carry their level, here XMM = 7 with PORTC = 0x12")]
	public void ReleasedPinsGiveTheHighAddress ()
	{
		Cpu.WriteData (DDRC, 0xff);
		Cpu.WriteData (PORTC, 0x12);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (XMCRB, 7);
		Cpu.WriteData (0xe345, 0x77);
		Cpu.WriteData (XMCRB, 4); // PC7:4 released: A11:8 from the CPU's address
		Cpu.WriteData (0xe345, 0x88);
		Assert.Multiple (() => {
			Assert.That (_xmem.Memory[0x1245], Is.EqualTo (0x77));
			Assert.That (_xmem.Memory[0x1345], Is.EqualTo (0x88));
			Assert.That (_xmem.BusAddress (0xe345), Is.EqualTo (0x1345));
		});
	}

	[Test (Description = "XMCRB bits 6:3 \"are reserved and will always read as zero\"; XMBK and XMM2:0 read back")]
	public void XmcrbReservedBitsReadZero ()
	{
		Cpu.WriteData (XMCRB, 0xff);
		Assert.That (Cpu.ReadData (XMCRB), Is.EqualTo (XMBK | 7));
	}

	[Test (Description = "A host that models the device gets the bus address and the byte, and answers the reads; Memory is not used")]
	public void CallbacksReplaceTheMemory ()
	{
		var written = new List<(ushort, byte)> ();
		var read = new List<ushort> ();
		_xmem.WriteExternal = (address, value) => written.Add ((address, value));
		_xmem.ReadExternal = address => { read.Add (address); return 0x42; };
		Cpu.WriteData (DDRC, 0xff);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (XMCRB, XMM1);
		Load ("sts 0x4001, r16", "lds r17, 0xc002");
		Cpu.Mmio.Data[16] = 0x99;
		RunInstructions (2);
		Assert.Multiple (() => {
			Assert.That (written, Is.EqualTo (new[] { ((ushort)0x0001, (byte)0x99) }));
			Assert.That (read, Is.EqualTo (new[] { (ushort)0x0002 }));
			Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0x42));
			Assert.That (_xmem.Memory[0x0001], Is.Zero);
		});
	}

	[Test (Description = "Without SRE an address above the internal SRAM is beyond the data array and throws, as on a CPU without the interface")]
	public void WithoutSreAnExternalAddressThrowsAsBefore ()
	{
		Load ("lds r16, 0x2200", "sts 0xffff, r16");
		Assert.Throws<IndexOutOfRangeException> (() => _decoder.Decode (Cpu));
		Cpu.Pc = 2;
		Assert.Throws<IndexOutOfRangeException> (() => _decoder.Decode (Cpu));
	}

	[Test (Description = "Writing SRE to zero \"disables the External Memory Interface\": the external addresses throw again")]
	public void ClearingSreDisablesTheInterface ()
	{
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (0x3000, 0x11);
		Cpu.WriteData (XMCRA, 0);
		Load ("lds r16, 0x3000", "sts 0x3000, r16");
		Assert.Throws<IndexOutOfRangeException> (() => _decoder.Decode (Cpu));
		Cpu.Pc = 2;
		Assert.Throws<IndexOutOfRangeException> (() => _decoder.Decode (Cpu));
		Assert.Multiple (() => {
			Assert.That (_xmem.Memory[0x3000], Is.EqualTo (0x11));
			Assert.That (_xmem.Enabled, Is.False);
		});
	}

	[Test (Description = "A reset clears XMCRA and XMCRB (initial value 0): the interface is off and the pins are released; the external memory keeps its contents")]
	public void ResetDisablesTheInterface ()
	{
		Cpu.WriteData (XMCRA, SRE | 0x2f);
		Cpu.WriteData (XMCRB, XMBK);
		Cpu.WriteData (0x5000, 0x66);
		Cpu.Reset ();
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (XMCRA), Is.Zero);
			Assert.That (Cpu.ReadData (XMCRB), Is.Zero);
			Assert.That (_xmem.Enabled, Is.False);
			Assert.That (_xmem.Memory[0x5000], Is.EqualTo (0x66));
			Assert.That (_portG.GetPinState (0), Is.EqualTo (PinState.Input));
			Assert.That (_portC.GetPinState (7), Is.EqualTo (PinState.Input));
		});
		Assert.Throws<IndexOutOfRangeException> (() => Cpu.ReadData (0x5000));
		Cpu.WriteData (XMCRA, SRE);
		Assert.That (Cpu.ReadData (0x5000), Is.EqualTo (0x66));
	}

	[Test (Description = "\"The SRE bit overrides any pin direction settings\": AD7:0 are inputs between accesses with PORTA's pull-ups, A15:8 outputs, WR and RD high, ALE low")]
	public void SreTakesThePins ()
	{
		Cpu.WriteData (DDRA, 0xff);
		Cpu.WriteData (PORTA, 0x0f);
		Cpu.WriteData (DDRC, 0x00);
		Cpu.WriteData (XMCRA, SRE);
		Assert.Multiple (() => {
			Assert.That (_portA.GetPinState (0), Is.EqualTo (PinState.InputPullup));
			Assert.That (_portA.GetPinState (7), Is.EqualTo (PinState.Input));
			for (byte pin = 0; pin < 8; pin++) Assert.That (_portC.GetPinState (pin), Is.EqualTo (PinState.Low), $"PC{pin}");
			Assert.That (_portG.GetPinState (0), Is.EqualTo (PinState.High), "WR");
			Assert.That (_portG.GetPinState (1), Is.EqualTo (PinState.High), "RD");
			Assert.That (_portG.GetPinState (2), Is.EqualTo (PinState.Low), "ALE");
			Assert.That (_portG.GetPinState (3), Is.EqualTo (PinState.Input), "PG3 is not the interface's");
		});
	}

	[Test (Description = "XMM releases port C pins \"for normal Port Pin function\" (Table 9-4), and SRE cleared gives every pin back")]
	public void XmmAndSreGiveThePinsBack ()
	{
		Cpu.WriteData (DDRC, 0xc0);
		Cpu.WriteData (PORTC, 0x80);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (XMCRB, XMM1);
		Assert.Multiple (() => {
			Assert.That (_portC.GetPinState (7), Is.EqualTo (PinState.High));
			Assert.That (_portC.GetPinState (6), Is.EqualTo (PinState.Low));
			Assert.That (_portC.GetPinState (5), Is.EqualTo (PinState.Low));
			Assert.That (Cpu.ReadData (PINC) & 0xc0, Is.EqualTo (0x80));
		});
		Cpu.WriteData (XMCRA, 0);
		Assert.Multiple (() => {
			Assert.That (_portC.GetPinState (5), Is.EqualTo (PinState.Input));
			Assert.That (_portG.GetPinState (0), Is.EqualTo (PinState.Input));
			Assert.That (_portA.GetPinState (0), Is.EqualTo (PinState.Input));
		});
	}

	// The stack in external memory: SP at 0x8000, with one wait state in the sector (SRW11:10 = 01)
	[TestCase (0, TestName = "A stack in external memory: each byte pushed or popped costs one cycle more")]
	[TestCase (1, TestName = "A stack in external memory with one wait state: two cycles more a byte")]
	public void StackInExternalMemory (int waitStates)
	{
		var perByte = 1UL + (ulong)waitStates;
		Load (
			"rcall sub",        // word 0
			"push r16",         // word 1
			"pop r17",          // word 2
			"break",            // word 3
			"sub: ret");        // word 4
		Cpu.WriteData (XMCRA, (byte)(SRE | waitStates << 2));
		Cpu.Mmio.Data[93] = 0x00;
		Cpu.Mmio.Data[94] = 0x80;
		Cpu.Mmio.Data[16] = 0x5a;
		var bytes = Cpu.Pc22Bits ? 3UL : 2UL;

		var before = Cpu.Cycles;
		_decoder.Decode (Cpu);
		var call = Cpu.Cycles - before;
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (4u));
			Assert.That (Cpu.Sp, Is.EqualTo (0x8000 - (int)bytes));
			Assert.That (_xmem.Memory[0x8000], Is.EqualTo (1), "the low byte of the return address, on the external bus");
			Assert.That (call, Is.EqualTo ((Cpu.Pc22Bits ? 4UL : 3UL) + bytes * perByte));
		});

		before = Cpu.Cycles;
		_decoder.Decode (Cpu);
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (1u), "returned");
			Assert.That (Cpu.Sp, Is.EqualTo (0x8000));
			Assert.That (Cpu.Cycles - before, Is.EqualTo ((Cpu.Pc22Bits ? 5UL : 4UL) + bytes * perByte));
		});

		before = Cpu.Cycles;
		_decoder.Decode (Cpu);
		_decoder.Decode (Cpu);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0x5a));
			Assert.That (Cpu.Cycles - before, Is.EqualTo (2 + 2 + 2 * perByte), "PUSH and POP, two cycles each and the external byte");
		});
	}

	[Test (Description = "An interrupt taken with the stack in external memory pushes the return address there")]
	public void InterruptWithTheStackInExternalMemory ()
	{
		Load ("nop", "nop");
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Mmio.Data[93] = 0xff;
		Cpu.Mmio.Data[94] = 0x7f;
		Cpu.Mmio.Data[95] = 0x80;
		Cpu.Mmio.Data[0x6e] = 1;
		Cpu.Pc = 1;
		var bytes = Cpu.Pc22Bits ? 3 : 2;
		Cpu.SetInterruptFlag (new AVR8Sharp.Core.InterruptConfig (0x10, 0x6e, 1, 0x35, 1));
		var before = Cpu.Cycles;

		Cpu.Tick ();

		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (0x10u));
			Assert.That (_xmem.Memory[0x7fff], Is.EqualTo (1));
			Assert.That (Cpu.Sp, Is.EqualTo (0x7fff - bytes));
			Assert.That (Cpu.Cycles - before, Is.EqualTo ((ulong)((Cpu.Pc22Bits ? 5 : 4) + bytes)));
		});
	}

	[Test (Description = "With the interface off, a stack pointer beyond RAM is what it was: nowhere to push, and an underflow on a return")]
	public void StackBeyondRamWithoutTheInterface ()
	{
		Load ("push r16", "ret");
		Cpu.Mmio.Data[93] = 0x00;
		Cpu.Mmio.Data[94] = 0x80;

		var push = Assert.Throws<IndexOutOfRangeException> (() => _decoder.Decode (Cpu));
		Assert.That (push!.Message, Does.Contain ("stack pointer 0x8000 is beyond the end of RAM"));
		Cpu.Pc = 1;
		Assert.Throws<AVR8Sharp.Core.AvrStackUnderflowException> (() => _decoder.Decode (Cpu));
	}

	// ── The bus on the pins: Figures 9-3 to 9-6 ─────────────────────────────

	const int PINA = 0x20;
	const int PING = 0x32;

	// Every change on ports A, C and G, with the cycle Cpu.EventCycle gives it: "AD=45" or "AD=Z" for AD7:0 driven
	// or released, "A=23" for A15:8, "ALE=1", "RD=0", "WR=1"
	private List<string> Listen ()
	{
		var log = new List<string> ();
		var lastG = (byte)0x03;
		var lastAdDriven = false;
		_portA.AddListener ((value, _) => {
			var driven = _portA.GetPinState (0) is PinState.High or PinState.Low;
			if (!driven && !lastAdDriven) return;
			lastAdDriven = driven;
			log.Add ($"{Cpu.EventCycle}: AD={(driven ? value.ToString ("X2") : "Z")}");
		});
		_portC.AddListener ((value, _) => log.Add ($"{Cpu.EventCycle}: A={value:X2}"));
		_portG.AddListener ((value, _) => {
			string[] names = ["WR", "RD", "ALE"];
			for (var bit = 0; bit < 3; bit++) {
				if (((value ^ lastG) & (1 << bit)) != 0) log.Add ($"{Cpu.EventCycle}: {names[bit]}={(value >> bit) & 1}");
			}
			lastG = value;
		});
		return log;
	}

	// Runs the instruction at pc from cycle 0; returns its cycles
	private ulong RunAt (int pc)
	{
		Cpu.Pc = (uint)pc;
		Cpu.Cycles = 0;
		_decoder.Decode (Cpu);
		return Cpu.Cycles;
	}

	[TestCase (0, TestName = "A read without wait states: the address and ALE in T2, RD low in T3 (Figure 9-3)")]
	[TestCase (1, TestName = "A read with one wait state: RD low for two cycles (Figure 9-4)")]
	[TestCase (2, TestName = "A read with two wait states: RD low for three cycles (Figure 9-5)")]
	[TestCase (3, TestName = "A read with SRWn1:0 = 11: RD low for three cycles, and one more before the next address (Figure 9-6)")]
	public void ReadCycleOnThePins (int wait)
	{
		Load ("lds r16, 0x8345");
		Cpu.WriteData (XMCRA, (byte)(SRE | wait << 2));
		_xmem.Memory[0x8345] = 0x5a;
		var log = Listen ();
		var cycles = RunAt (0);
		var rise = 3 + (wait == 3 ? 2 : wait);
		Assert.Multiple (() => {
			Assert.That (log, Is.EqualTo (new[] {
				"1: A=83", "1: AD=45", "1: ALE=1",
				"2: ALE=0", "2: AD=Z", "2: RD=0",
				$"{rise}: RD=1",
			}));
			Assert.That (cycles, Is.EqualTo ((ulong)(3 + wait)));
			Assert.That (Cpu.Mmio.Data[16], Is.EqualTo (0x5a));
		});
	}

	[TestCase (0, TestName = "A write without wait states: the data from T3, WR low in T3, AD7:0 released after T4 (Figure 9-3)")]
	[TestCase (1, TestName = "A write with one wait state: WR low for two cycles (Figure 9-4)")]
	[TestCase (2, TestName = "A write with two wait states: WR low for three cycles (Figure 9-5)")]
	[TestCase (3, TestName = "A write with SRWn1:0 = 11: WR low for three cycles, the data held through the extra cycle (Figure 9-6)")]
	public void WriteCycleOnThePins (int wait)
	{
		Load ("sts 0x8345, r16");
		Cpu.WriteData (XMCRA, (byte)(SRE | wait << 2));
		Cpu.Mmio.Data[16] = 0xc3;
		var log = Listen ();
		var cycles = RunAt (0);
		var rise = 3 + (wait == 3 ? 2 : wait);
		Assert.Multiple (() => {
			Assert.That (log, Is.EqualTo (new[] {
				"1: A=83", "1: AD=45", "1: ALE=1",
				"2: ALE=0", "2: AD=C3", "2: WR=0",
				$"{rise}: WR=1",
				$"{3 + wait + 1}: AD=Z",
			}));
			Assert.That (cycles, Is.EqualTo ((ulong)(3 + wait)));
			Assert.That (_xmem.Memory[0x8345], Is.EqualTo (0xc3));
		});
	}

	[Test (Description = "Each sector has its own wait states (Table 9-2, 9-3): SRL = 010 puts the limit at 0x4000, one wait state below and two above")]
	public void TheSectorChoosesTheStrobeLength ()
	{
		Load ("ld r16, X", "st X, r16");
		Cpu.WriteData (XMCRA, SRE | 2 << 4 | 2 << 2 | 1);
		_xmem.Memory[0x3fff] = 0xff;
		var log = Listen ();
		Cpu.Mmio.DataView.SetUint16 (26, 0x3fff, true);
		RunAt (0);
		Assert.That (log, Has.Member ("4: RD=1"), "lower sector, one wait state");
		log.Clear ();
		Cpu.Mmio.DataView.SetUint16 (26, 0x4000, true);
		RunAt (1);
		Assert.That (log, Is.EqualTo (new[] {
			"1: A=40", "1: AD=00", "1: ALE=1",
			"2: ALE=0", "2: AD=FF", "2: WR=0",
			"5: WR=1", "6: AD=Z",
		}), "upper sector, two wait states; ST writes the 0xff the load took");
	}

	[Test (Description = "Pins XMM releases are port pins (Table 9-4): with XMM1 the address goes out on PC5:0 only, PC7:6 keep PORTC")]
	public void XmmLeavesTheReleasedPinsAlone ()
	{
		Load ("sts 0xe345, r16");
		Cpu.WriteData (DDRC, 0xc0);
		Cpu.WriteData (PORTC, 0x40);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (XMCRB, XMM1);
		var log = Listen ();
		RunAt (0);
		Assert.Multiple (() => {
			Assert.That (log[0], Is.EqualTo ("1: A=63"), "A13:8 = 0x23, PC7:6 = 01 from PORTC");
			Assert.That (Cpu.ReadData (PINC), Is.EqualTo (0x63));
			Assert.That (_xmem.Memory[0x6345], Is.EqualTo (Cpu.Mmio.Data[16]));
		});
	}

	// From the review: the release of AD7:0 is dated cycle 4, after the IN; "a level on the pin at cycle t reads in
	// PINx from t + 1", so IN in cycle 3 still reads the written byte, not PORTA's pull-ups
	[TestCase (false, TestName = "IN PINA right after an external write reads the data, nobody listening")]
	[TestCase (true, TestName = "IN PINA right after an external write reads the data, with a listener")]
	public void InPinaRightAfterAnExternalWriteReadsTheData (bool listening)
	{
		Load ("sts 0x9876, r16", "in r17, 0x00");
		Cpu.WriteData (PORTA, 0x0f);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Mmio.Data[16] = 0xc3;
		var released = ulong.MaxValue;
		if (listening) _portA.AddListener ((_, _) => { if (_portA.GetPinState (7) == PinState.Input) released = Cpu.EventCycle; });
		Cpu.Cycles = 0;
		_decoder.Decode (Cpu);
		Assert.That (Cpu.Cycles, Is.EqualTo (3));
		_decoder.Decode (Cpu);
		if (listening) Assert.That (released, Is.EqualTo (4), "the bus dates the release of AD7:0 after the IN");
		Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0xc3), "IN in cycle 3 reads AD7:0 as they were before the release dated cycle 4");
	}

	// The instruction after the access starts on the cycle E the access ends on, and IN, SBIC and SBIS read PINx in
	// that cycle: they see the pins of cycle E - 1. For LDS/STS 0x9876 or 0x0345 from cycle 0, with PORTA = 0x0F,
	// r16 = 0xC3 and 0x5A in the memory: E = 3 + SRW (2 for the internal access); A15:8 went out in cycle 1; the
	// strobe rises at 3 + n (n = 0, 1, 2, 2), the write data leaves at E + 1, the memory's data at the strobe's
	// rise, the internal address and ALE at E. The internal access is a load, or a store with the keeper on.
	public enum Kind { Read, Write, Internal }

	[Test]
	public void InRightAfterAnAccessSeesTheCycleBefore (
		[Values] Kind kind, [Range (0, 3)] int wait, [Values] bool keeper, [Values] bool listening, [Values ('A', 'C', 'G')] char port)
	{
		var address = kind == Kind.Internal ? "0x0345" : "0x9876";
		var pin = port switch { 'A' => "0x00", 'C' => "0x06", _ => "0x12" };
		Load (kind == Kind.Write || kind == Kind.Internal && keeper ? $"sts {address}, r16" : $"lds r18, {address}", $"in r17, {pin}");
		Cpu.WriteData (PORTA, 0x0f);
		Cpu.WriteData (XMCRA, (byte)(SRE | wait << 2));
		if (keeper) Cpu.WriteData (XMCRB, XMBK);
		Cpu.Mmio.Data[16] = 0xc3;
		_xmem.Memory[0x9876] = 0x5a;
		if (listening) Listen ();
		var strobeLate = wait == 3;
		int expected = (kind, port) switch {
			(Kind.Internal, 'A') => 0x45,
			(Kind.Internal, 'C') => 0x03,
			(Kind.Internal, _) => 0x07,
			(Kind.Write, 'A') => 0xc3,
			// with SRWn1:0 = 11 the memory let go a cycle before E: the pull-ups, and the keeper under them
			(Kind.Read, 'A') => !strobeLate ? 0x5a : keeper ? 0x5f : 0x0f,
			(_, 'C') => 0x98,
			(Kind.Write, _) => strobeLate ? 0x03 : 0x02,
			_ => strobeLate ? 0x03 : 0x01,
		};
		Cpu.Cycles = 0;
		_decoder.Decode (Cpu);
		Assert.That (Cpu.Cycles, Is.EqualTo (kind == Kind.Internal ? 2UL : 3UL + (ulong)wait));
		_decoder.Decode (Cpu);
		Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (expected));
	}

	[TestCase ("nop", TestName = "No PINx read is armed after an access when the next instruction does not read PINx")]
	[TestCase ("in r17, 0x03", TestName = "No PINx read is armed after an access when the next instruction reads another port")]
	public void NothingStaysArmed (string next)
	{
		var field = typeof (AVR8Sharp.Core.Memory.MmioController)
			.GetField ("_readHooks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
		Load ("sts 0x9876, r16", next, "in r17, 0x00", "lds r18, 0x9876", next, "in r19, 0x12");
		Cpu.WriteData (PORTA, 0x0f);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Mmio.Data[16] = 0xc3;
		_decoder.Decode (Cpu);
		var hooks = (Func<ushort, byte>?[])field.GetValue (Cpu.Mmio)!;
		Assert.Multiple (() => {
			Assert.That (hooks[PINA], Is.Null);
			Assert.That (hooks[PINC], Is.Null);
			Assert.That (hooks[PING], Is.Null);
		});
		RunInstructions (5);
		Assert.Multiple (() => {
			Assert.That (hooks[PINA], Is.Null);
			Assert.That (hooks[PING], Is.Null);
			Assert.That (Cpu.Mmio.Data[19] & 7, Is.EqualTo (0x03));
		});
	}

	[Test (Description = "With SRE cleared again, by a write or by a reset, the internal SRAM is plain memory: a load there goes through no hook")]
	public void InternalSramReadsAreUnhookedWithSreCleared ()
	{
		var field = typeof (AVR8Sharp.Core.Memory.MmioController)
			.GetField ("_readHooks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
		Func<ushort, byte>? Hook (int address) => ((Func<ushort, byte>?[])field.GetValue (Cpu.Mmio)!)[address];
		Cpu.WriteData (XMCRA, SRE);
		Assert.That (Hook (0x300), Is.Not.Null, "SRE set: internal accesses show on the bus");
		Cpu.WriteData (XMCRA, 0);
		Assert.Multiple (() => {
			Assert.That (Hook (0x200), Is.Null);
			Assert.That (Hook (0x300), Is.Null);
			Assert.That (Hook (0x21ff), Is.Null);
			Assert.That (Hook (0x2200), Is.Not.Null, "the external addresses keep theirs");
		});
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Reset ();
		Assert.That (Hook (0x300), Is.Null, "a reset clears SRE");
	}

	[Test (Description = "\"also an internal access will cause activity on address, data and ALE ports, but the RD and WR strobes will not toggle during internal access\"")]
	public void AnInternalAccessShowsTheAddressWithoutStrobes ()
	{
		Load ("lds r16, 0x0345", "sts 0x1234, r16");
		Cpu.WriteData (XMCRA, SRE);
		var log = Listen ();
		RunAt (0);
		Assert.That (log, Is.EqualTo (new[] { "1: A=03", "1: AD=45", "1: ALE=1", "2: ALE=0", "2: AD=Z" }));
		log.Clear ();
		RunAt (2);
		Assert.That (log, Is.EqualTo (new[] { "1: A=12", "1: AD=34", "1: ALE=1", "2: ALE=0", "2: AD=Z" }));
	}

	// ── The stack in the internal SRAM: "also an internal access will cause activity on address, data and ALE ports,
	// but the RD and WR strobes will not toggle during internal access" ───────────────────────────────────────

	// The low address of each byte put on AD7:0, with its cycle, and the cycles ALE rises on; RD and WR must not move
	private static (string[] Addresses, string[] AleRises) BusBytes (List<string> log)
	{
		Assert.That (log.Where (entry => entry.Contains ("RD=") || entry.Contains ("WR=")), Is.Empty, "no strobe");
		return (log.Where (entry => entry.Contains ("AD=") && !entry.EndsWith ("=Z")).ToArray (),
			log.Where (entry => entry.EndsWith ("ALE=1")).Select (entry => entry.Split (':')[0]).ToArray ());
	}

	private void StackAt (int sp)
	{
		Cpu.Mmio.Data[93] = (byte)sp;
		Cpu.Mmio.Data[94] = (byte)(sp >> 8);
	}

	[Test (Description = "PUSH and POP on the internal SRAM: the address of the byte in their second cycle with an ALE pulse, as ST and LD")]
	public void PushAndPopShowTheirByte ()
	{
		Load ("push r16", "pop r17");
		Cpu.WriteData (XMCRA, SRE);
		StackAt (0x21ff);
		Cpu.Mmio.Data[16] = 0x5a;
		var log = Listen ();
		Assert.That (RunAt (0), Is.EqualTo (2));
		Assert.That (log, Is.EqualTo (new[] { "1: A=21", "1: AD=FF", "1: ALE=1", "2: ALE=0", "2: AD=Z" }));
		log.Clear ();
		Assert.That (RunAt (1), Is.EqualTo (2));
		Assert.Multiple (() => {
			Assert.That (log, Is.EqualTo (new[] { "1: AD=FF", "1: ALE=1", "2: ALE=0", "2: AD=Z" }), "A15:8 already hold 0x21");
			Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0x5a));
			Assert.That (Cpu.Sp, Is.EqualTo (0x21ff));
		});
	}

	[Test (Description = "RCALL pushes three bytes in its four cycles, one a cycle from the second; RET pops them in its last three of five")]
	public void RcallAndRetShowEachByte ()
	{
		Load ("rcall sub", "nop", "sub: ret");
		Cpu.WriteData (XMCRA, SRE);
		StackAt (0x21ff);
		var log = Listen ();
		Assert.That (RunAt (0), Is.EqualTo (4));
		var (addresses, ale) = BusBytes (log);
		Assert.Multiple (() => {
			Assert.That (addresses, Is.EqualTo (new[] { "1: AD=FF", "2: AD=FE", "3: AD=FD" }), "low byte first, at SP, SP - 1, SP - 2");
			Assert.That (ale, Is.EqualTo (new[] { "1", "2", "3" }));
			Assert.That (log[0], Is.EqualTo ("1: A=21"));
			Assert.That (log.Last (), Is.EqualTo ("4: AD=Z"));
		});
		log.Clear ();
		Cpu.Cycles = 0;
		_decoder.Decode (Cpu);
		Assert.That (Cpu.Cycles, Is.EqualTo (5));
		(addresses, ale) = BusBytes (log);
		Assert.Multiple (() => {
			Assert.That (addresses, Is.EqualTo (new[] { "2: AD=FD", "3: AD=FE", "4: AD=FF" }));
			Assert.That (ale, Is.EqualTo (new[] { "2", "3", "4" }));
			Assert.That (Cpu.Pc, Is.EqualTo (1u));
			Assert.That (Cpu.Sp, Is.EqualTo (0x21ff));
		});
	}

	[Test (Description = "CALL pushes the three bytes of the return address in the last three of its five cycles")]
	public void CallShowsThreeBytes ()
	{
		Load ("call sub", "sub: nop");
		Cpu.WriteData (XMCRA, SRE);
		StackAt (0x1000);
		var log = Listen ();
		Assert.That (RunAt (0), Is.EqualTo (5));
		var (addresses, ale) = BusBytes (log);
		Assert.Multiple (() => {
			Assert.That (log[0], Is.EqualTo ("2: A=10"));
			Assert.That (addresses, Is.EqualTo (new[] { "2: AD=00", "3: AD=FF", "4: AD=FE" }));
			Assert.That (ale, Is.EqualTo (new[] { "2", "3", "4" }));
			Assert.That (Cpu.Mmio.Data[0x1000], Is.EqualTo (2), "the return address, low byte");
		});
	}

	[Test (Description = "ICALL and EICALL push like RCALL: three bytes from their second cycle")]
	public void IcallAndEicallShowThreeBytes ()
	{
		Load ("icall", "eicall");
		Cpu.WriteData (XMCRA, SRE);
		foreach (var pc in new[] { 0, 1 }) {
			StackAt (0x21ff);
			Cpu.Mmio.Data[30] = 2;
			Cpu.Mmio.Data[31] = 0;
			var log = Listen ();
			Assert.That (RunAt (pc), Is.EqualTo (4));
			var (addresses, ale) = BusBytes (log);
			Assert.That (ale, Is.EqualTo (new[] { "1", "2", "3" }), $"pc {pc}");
			Assert.That (addresses.Select (entry => entry.Split (": ")[1]), Is.EqualTo (new[] { "AD=FF", "AD=FE", "AD=FD" }));
		}
	}

	[Test (Description = "The interrupt entry pushes the program counter in the last three of its five cycles, and RETI pops it like RET")]
	public void InterruptAndRetiShowEachByte ()
	{
		Load ("nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "nop", "reti");
		Cpu.WriteData (XMCRA, SRE);
		StackAt (0x2100);
		Cpu.Mmio.Data[95] = 0x80;
		Cpu.Mmio.Data[0x6e] = 1;
		Cpu.Pc = 1;
		Cpu.SetInterruptFlag (new AVR8Sharp.Core.InterruptConfig (0x10, 0x6e, 1, 0x35, 1));
		var log = Listen ();
		Cpu.Cycles = 0;
		Cpu.Tick ();
		var (addresses, ale) = BusBytes (log);
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (0x10u));
			Assert.That (addresses, Is.EqualTo (new[] { "2: AD=00", "3: AD=FF", "4: AD=FE" }));
			Assert.That (ale, Is.EqualTo (new[] { "2", "3", "4" }));
		});
		log.Clear ();
		Cpu.Cycles = 0;
		_decoder.Decode (Cpu);
		(addresses, ale) = BusBytes (log);
		Assert.Multiple (() => {
			Assert.That (Cpu.Pc, Is.EqualTo (1u));
			Assert.That (addresses, Is.EqualTo (new[] { "2: AD=FE", "3: AD=FF", "4: AD=00" }));
			Assert.That (ale, Is.EqualTo (new[] { "2", "3", "4" }));
		});
	}

	[Test (Description = "With SRE clear the stack instructions show nothing on the pins")]
	public void WithoutSreTheStackShowsNothing ()
	{
		Load ("push r16", "pop r17", "rcall sub", "sub: ret");
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (XMCRA, 0);
		StackAt (0x21ff);
		var log = Listen ();
		Cpu.Mmio.Data[16] = 0x77;
		RunInstructions (4);
		Assert.Multiple (() => {
			Assert.That (log, Is.Empty);
			Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0x77));
			Assert.That (Cpu.Pc, Is.EqualTo (3u));
		});
	}

	[TestCase (false, TestName = "The stack limits hold as before with SRE clear")]
	[TestCase (true, TestName = "The stack limits hold as before with SRE set")]
	public void StackLimitsHoldAsBefore (bool sre)
	{
		Load ("push r16", "rcall sub", "pop r17", "sub: ret");
		if (sre) Cpu.WriteData (XMCRA, SRE);
		Cpu.StackLowLimit = 0x1000;
		StackAt (0x0fff);
		var push = Assert.Throws<AVR8Sharp.Core.AvrStackOverflowException> (() => RunAt (0));
		StackAt (0x1001);
		var call = Assert.Throws<AVR8Sharp.Core.AvrStackOverflowException> (() => RunAt (1));
		Assert.That (Cpu.Sp, Is.EqualTo (0x1001), "nothing pushed");
		Cpu.StackLowLimit = 0;
		// The top of the data array: a pop past it underflows without the interface and reaches the external memory with it
		StackAt (0x21ff);
		if (sre) {
			_xmem.Memory[0x2200] = 0x42;
			RunAt (2);
			Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0x42));
			// RET across the end of the internal SRAM: 0x21FF inside, 0x2200 and 0x2201 outside
			StackAt (0x21fe);
			Cpu.Mmio.Data[0x21ff] = 0;
			_xmem.Memory[0x2200] = 0;
			_xmem.Memory[0x2201] = 0x05;
			RunAt (3);
			Assert.That (Cpu.Pc, Is.EqualTo (5u));
		} else {
			Assert.Throws<AVR8Sharp.Core.AvrStackUnderflowException> (() => RunAt (2));
			StackAt (0x21fe);
			Assert.Throws<AVR8Sharp.Core.AvrStackUnderflowException> (() => RunAt (3));
		}
		Assert.Multiple (() => {
			Assert.That (push!.Message, Does.Contain ("0x0FFF"));
			Assert.That (call!.Message, Does.Contain ("0x0FFF"));
		});
	}

	[Test (Description = "Back-to-back accesses: the high address stays (\"Prev. addr.\") and a second load starts its own ALE pulse in its T1, the T4 of the first")]
	public void BackToBackAccesses ()
	{
		Load ("lds r16, 0x8345", "lds r17, 0x8346");
		Cpu.WriteData (XMCRA, SRE);
		var log = Listen ();
		RunAt (0);
		_decoder.Decode (Cpu);
		Assert.That (log, Is.EqualTo (new[] {
			"1: A=83", "1: AD=45", "1: ALE=1", "2: ALE=0", "2: AD=Z", "2: RD=0", "3: RD=1",
			"4: AD=46", "4: ALE=1", "5: ALE=0", "5: AD=Z", "5: RD=0", "6: RD=1",
		}));
	}

	[Test (Description = "The bytes a call pushes to a stack in external memory each have their own bus cycle, one after the other")]
	public void ACallPushesByteAfterByte ()
	{
		Load ("rcall sub", "sub: ret");
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Mmio.Data[93] = 0x00;
		Cpu.Mmio.Data[94] = 0x80;
		var log = Listen ();
		RunAt (0);
		var strobes = log.Where (entry => entry.EndsWith ("WR=0")).ToList ();
		Assert.That (strobes, Is.EqualTo (Cpu.Pc22Bits
			? new[] { "2: WR=0", "5: WR=0", "8: WR=0" }
			: new[] { "2: WR=0", "5: WR=0" }));
	}

	[TestCase (false, TestName = "PINA, PINC and PING read the bus after an access, with nobody listening")]
	[TestCase (true, TestName = "PINA, PINC and PING read the bus after an access, with a listener")]
	public void PinRegistersReadTheBus (bool listening)
	{
		Load ("sts 0x9876, r16", "lds r17, 0xa001");
		Cpu.WriteData (PORTA, 0x0f);
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Mmio.Data[16] = 0xc3;
		_xmem.Memory[0xa001] = 0x5a;
		if (listening) Listen ();
		RunAt (0);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (PINC), Is.EqualTo (0x98), "\"Address\" stays on A15:8");
			Assert.That (Cpu.ReadData (PING) & 7, Is.EqualTo (0x03), "ALE low, RD and WR high");
			Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x0f), "AD7:0 released, PORTA's pull-ups (PUOV)");
		});
		_decoder.Decode (Cpu);
		Assert.Multiple (() => {
			Assert.That (Cpu.Mmio.Data[17], Is.EqualTo (0x5a));
			Assert.That (Cpu.ReadData (PINC), Is.EqualTo (0xa0));
			Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x0f));
		});
	}

	[TestCase (false, TestName = "The bus keeper holds the last byte on AD7:0, with nobody listening")]
	[TestCase (true, TestName = "The bus keeper holds the last byte on AD7:0, with a listener")]
	public void TheBusKeeperHoldsTheLastByte (bool listening)
	{
		Load ("sts 0x9876, r16", "lds r17, 0xa001", "lds r18, 0x0300");
		Cpu.WriteData (XMCRA, SRE);
		Cpu.WriteData (XMCRB, XMBK);
		Cpu.Mmio.Data[16] = 0xc3;
		_xmem.Memory[0xa001] = 0x5a;
		if (listening) Listen ();
		RunAt (0);
		Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0xc3), "\"AD7:0 will keep the last driven value on the lines\": the written byte");
		_decoder.Decode (Cpu);
		Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x5a), "the byte the memory drove");
		_decoder.Decode (Cpu);
		Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x00), "the low address of the internal access");
		Cpu.WriteData (XMCRB, 0);
		Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x00), "without the keeper the lines float: PORTA = 0, no pull-up");
	}

	[Test (Description = "\"XMBK is not qualified with SRE, so even if the XMEM interface is disabled, the bus keepers are still activated as long as XMBK is one\"")]
	public void TheBusKeeperWorksWithoutTheInterface ()
	{
		Cpu.WriteData (XMCRB, XMBK);
		Cpu.WriteData (DDRA, 0xff);
		Cpu.WriteData (PORTA, 0x96);
		Cpu.WriteData (DDRA, 0x00);
		Cpu.WriteData (PORTA, 0x00);
		Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x96));
		_portA.SetPinValue (0, false);
		_portA.ReleasePin (0);
		Assert.That (Cpu.ReadData (PINA), Is.EqualTo (0x96 & ~1), "the keeper holds what the outside world left");
		Cpu.WriteData (XMCRB, 0);
		Assert.That (Cpu.ReadData (PINA), Is.Zero);
	}

	[Test (Description = "A device on the pins answers a read: AD7:0 driven from a listener of RD low are what the load takes at RD high; ReadExternal is not asked")]
	public void ADeviceOnThePinsAnswersARead ()
	{
		Load ("lds r16, 0x8345");
		Cpu.WriteData (XMCRA, SRE | 1 << 2);
		_xmem.Memory[0x8345] = 0x11;
		var asked = 0;
		_xmem.ReadExternal = _ => { asked++; return 0x11; };
		byte latched = 0;
		ulong? strobe = null;
		_portG.AddPinInputListener (2, high => { if (!high) latched = Cpu.Mmio.Data[PINA]; });
		_portG.AddPinInputListener (1, high => {
			if (!high) {
				strobe = Cpu.EventCycle;
				var answer = latched == 0x45 ? 0xa7 : 0;
				for (byte pin = 0; pin < 8; pin++) _portA.SetPinValue (pin, (answer & 1 << pin) != 0);
			} else {
				for (byte pin = 0; pin < 8; pin++) _portA.ReleasePin (pin);
			}
		});
		RunAt (0);
		Assert.Multiple (() => {
			Assert.That (latched, Is.EqualTo (0x45), "the low address on AD7:0 when ALE falls");
			Assert.That (strobe, Is.EqualTo (2));
			Assert.That (Cpu.Mmio.Data[16], Is.EqualTo (0xa7));
			Assert.That (asked, Is.Zero);
			Assert.That (_portA.GetPinState (0), Is.EqualTo (PinState.Input));
		});
	}

	[Test (Description = "Pins the host drives give their level, the others the device behind ReadExternal")]
	public void HostDrivenPinsAndTheCallbackShareAByte ()
	{
		Load ("lds r16, 0x8345");
		Cpu.WriteData (XMCRA, SRE);
		_xmem.ReadExternal = _ => 0x3c;
		for (byte pin = 0; pin < 4; pin++) _portA.SetPinValue (pin, pin == 0);
		RunAt (0);
		Assert.That (Cpu.Mmio.Data[16], Is.EqualTo (0x31));
	}

	[Test (Description = "A device on the pins stores a write: the address latched on ALE, the data on AD7:0 when WR rises")]
	public void ADeviceOnThePinsStoresAWrite ()
	{
		Load ("sts 0x8345, r16");
		Cpu.WriteData (XMCRA, SRE);
		Cpu.Mmio.Data[16] = 0x77;
		byte latched = 0;
		var stored = new List<(int, byte)> ();
		_portG.AddPinInputListener (2, high => { if (!high) latched = Cpu.Mmio.Data[PINA]; });
		_portG.AddPinInputListener (0, high => { if (high) stored.Add ((Cpu.Mmio.Data[PINC] << 8 | latched, Cpu.Mmio.Data[PINA])); });
		RunAt (0);
		Assert.That (stored, Is.EqualTo (new[] { (0x8345, (byte)0x77) }));
	}

	[Test (Description = "While SRE holds them, writes to PORTx and DDRx do not reach the pins; with SRE cleared \"the normal pin and data direction settings are used\"")]
	public void PortWritesWaitUntilSreIsCleared ()
	{
		Load ("sts 0x9876, r16");
		Cpu.WriteData (XMCRA, SRE);
		RunAt (0);
		Cpu.WriteData (DDRC, 0xff);
		Cpu.WriteData (PORTC, 0x55);
		Cpu.WriteData (DDRA, 0xff);
		Cpu.WriteData (PORTA, 0x00);
		Cpu.WriteData (0x34, 0x00); // PORTG
		Cpu.WriteData (0x33, 0x07); // DDRG
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (PINC), Is.EqualTo (0x98));
			Assert.That (_portA.GetPinState (0), Is.EqualTo (PinState.Input));
			Assert.That (Cpu.ReadData (PING) & 7, Is.EqualTo (0x03));
		});
		Cpu.WriteData (XMCRA, 0);
		Assert.Multiple (() => {
			Assert.That (Cpu.ReadData (PINC), Is.EqualTo (0x55));
			Assert.That (_portA.GetPinState (0), Is.EqualTo (PinState.Low));
			Assert.That (Cpu.ReadData (PING) & 7, Is.Zero);
		});
	}
}

/// <summary>An address above the data array, on a CPU without the external memory interface.</summary>
[TestFixture (typeof (SwitchDecoder))]
[TestFixture (typeof (LutDecoder))]
[TestFixture (typeof (NativeLutDecoder))]
public class WithoutExternalMemoryTests<TDecoder> : AvrTestBase where TDecoder : struct, IInstructionDecoder
{
	protected override ushort SramByteCount => 0x2100;

	[Test (Description = "Today an access beyond the data array throws IndexOutOfRangeException; a separate change decides what it should do")]
	public void AnAddressAboveTheDataArrayThrows ()
	{
		var assembler = new AVR8Sharp.Core.Utils.AvrAssembler ();
		Cpu.LoadProgram (assembler.Assemble ("lds r16, 0x2200\nsts 0xffff, r16\nld r16, X"));
		var decoder = new TDecoder ();
		Assert.Throws<IndexOutOfRangeException> (() => decoder.Decode (Cpu));
		Cpu.Pc = 2;
		Assert.Throws<IndexOutOfRangeException> (() => decoder.Decode (Cpu));
		Cpu.Pc = 4;
		Cpu.Mmio.DataView.SetUint16 (26, 0x2200, true);
		Assert.Throws<IndexOutOfRangeException> (() => decoder.Decode (Cpu));
	}
}
