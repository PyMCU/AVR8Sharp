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
