using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// Figures 9-3 to 9-6 of the ATmega640/1280/2560 datasheet, edge by edge, for every load and store that can reach
/// the external memory, in both sectors of every SRL2:0 setting and every SRWn1:0 setting of each sector.
/// The figures, read in the PDF (page 29 to 31), T1 being the first cycle of the instruction, an edge drawn in
/// the middle of a cycle placed at its end (docs/compat/index.md): A15:8 and AD7:0 carry the address from the
/// start of T2 with ALE high (it rises in the middle of T1); ALE falls in the middle of T2; RD or WR is low from
/// the start of T3 for one cycle (SRW = 00), two (01), three (10) or three with a fourth cycle of address hold
/// (11); a write drives the data from the middle of T2 to the end of the cycle after the access; a read releases
/// AD7:0 in the middle of T2.
/// </summary>
[TestFixture (typeof (SwitchDecoder))]
[TestFixture (typeof (LutDecoder))]
[TestFixture (typeof (NativeLutDecoder))]
public class Audit4M2560A_ExternalBusTimingTests<TDecoder> : AvrTestBase where TDecoder : struct, IInstructionDecoder
{
	const int XMCRA = 0x74;
	const int PINC = 0x26;
	const int SRE = 1 << 7;

	private TDecoder _decoder;
	private GpioPort _portA = null!;
	private GpioPort _portC = null!;
	private GpioPort _portG = null!;
	private ExternalMemoryPeripheral _xmem = null!;

	protected override ushort SramByteCount => 0x2100;
	protected override int FlashByteCount => 0x40000;

	protected override void SetupPeripherals ()
	{
		_decoder = new TDecoder ();
		_portA = new GpioPort (Cpu, GpioPort.Mega2560PortAConfig);
		_portC = new GpioPort (Cpu, GpioPort.Mega2560PortCConfig);
		_portG = new GpioPort (Cpu, GpioPort.Mega2560PortGConfig);
		_xmem = new ExternalMemoryPeripheral (Cpu, ExternalMemoryPeripheral.Atmega2560Config);
	}

	// Each access, its word in the program, whether it writes, and how its pointer is set for the target address
	private record Access (string Asm, bool Write, Action<AVR8Sharp.Core.Cpu, int> Point);

	static void SetPair (AVR8Sharp.Core.Cpu cpu, int reg, int value) => cpu.Mmio.DataView.SetUint16 (reg, (ushort)value, true);

	static readonly Access[] Accesses = [
		new ("lds r16, 0x2200", false, (_, _) => { }),
		new ("sts 0x2200, r16", true, (_, _) => { }),
		new ("ld r16, X", false, (c, a) => SetPair (c, X, a)),
		new ("ld r16, X+", false, (c, a) => SetPair (c, X, a)),
		new ("ld r16, -X", false, (c, a) => SetPair (c, X, a + 1)),
		new ("ldd r16, Y+1", false, (c, a) => SetPair (c, Y, a - 1)),
		new ("ld r16, Z", false, (c, a) => SetPair (c, Z, a)),
		new ("st X, r16", true, (c, a) => SetPair (c, X, a)),
		new ("st X+, r16", true, (c, a) => SetPair (c, X, a)),
		new ("st -X, r16", true, (c, a) => SetPair (c, X, a + 1)),
		new ("std Y+1, r16", true, (c, a) => SetPair (c, Y, a - 1)),
		new ("st Z, r16", true, (c, a) => SetPair (c, Z, a)),
		new ("push r16", true, (c, a) => SetPair (c, SP, a)),
		new ("pop r16", false, (c, a) => SetPair (c, SP, a - 1)),
	];

	static readonly int[] UpperSectorStart = [0x2200, 0x2200, 0x4000, 0x6000, 0x8000, 0xa000, 0xc000, 0xe000];

	static bool IsDirect (Access a) => a.Asm.StartsWith ("lds") || a.Asm.StartsWith ("sts");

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
		_portG.AddListener ((value, _) => {
			string[] names = ["WR", "RD", "ALE"];
			for (var bit = 0; bit < 3; bit++) {
				if (((value ^ lastG) & (1 << bit)) != 0) log.Add ($"{Cpu.EventCycle}: {names[bit]}={(value >> bit) & 1}");
			}
			lastG = value;
		});
		return log;
	}

	// What the figure of SRWn1:0 = wait draws for an access at address, T1 at cycle 0
	static string[] Figure (int address, bool write, byte data, int wait)
	{
		var strobeEnd = 3 + (wait == 3 ? 2 : wait);
		var lo = (address & 0xff).ToString ("X2");
		return write
			? [ $"1: AD={lo}", "1: ALE=1", "2: ALE=0", $"2: AD={data:X2}", "2: WR=0", $"{strobeEnd}: WR=1", $"{4 + wait}: AD=Z" ]
			: [ $"1: AD={lo}", "1: ALE=1", "2: ALE=0", "2: AD=Z", "2: RD=0", $"{strobeEnd}: RD=1" ];
	}

	[Test (Description = "Figures 9-3 to 9-6, \"External Data Memory Cycles\" without wait-state, SRWn1:0 = 01, 10 and 11, edge by edge for each load and store, at both ends of both sectors of every SRL2:0 setting (Table 9-2) and every SRWn1:0 setting of each sector (Table 9-3)")]
	public void EveryAccessFollowsTheFigureOfItsSector ()
	{
		var assembler = new AVR8Sharp.Core.Utils.AvrAssembler ();
		var program = assembler.Assemble (string.Join ("\n", Accesses.Select (a => a.Asm)));
		Assert.That (assembler.Errors, Is.Empty);
		Cpu.LoadProgram (program);
		// LDS and STS take two words
		var starts = new int[Accesses.Length];
		for (var i = 1; i < Accesses.Length; i++) starts[i] = starts[i - 1] + (IsDirect (Accesses[i - 1]) ? 2 : 1);
		var log = Listen ();
		Assert.Multiple (() => {
			var failures = 0;
			for (var srl = 0; srl < 8; srl++)
			for (var lower = 0; lower < 4; lower++)
			for (var upper = 0; upper < 4; upper++) {
				Cpu.WriteData (XMCRA, (byte)(SRE | srl << 4 | upper << 2 | lower));
				var limit = UpperSectorStart[srl];
				foreach (var address in new[] { 0x2200, limit - 1, limit, 0xffff }) {
					if (address < 0x2200) continue;
					var wait = address < limit ? lower : upper;
					for (var i = 0; i < Accesses.Length && failures < 20; i++) {
						var a = Accesses[i];
						if (IsDirect (a)) Cpu.ProgramMemory[starts[i] + 1] = (ushort)address;
						a.Point (Cpu, address);
						var data = (byte)(address * 7 + i);
						Cpu.Mmio.Data[16] = data;
						_xmem.Memory[address] = (byte)~data;
						log.Clear ();
						Cpu.Pc = (uint)starts[i];
						Cpu.Cycles = 0;
						_decoder.Decode (Cpu);
						var cycles = Cpu.Cycles;
						var where = $"{a.Asm} at 0x{address:X4}, SRL {srl}, SRW0 {lower}, SRW1 {upper}";
						var ok = log.SequenceEqual (Figure (address, a.Write, data, wait))
							&& cycles == 3UL + (ulong)wait
							&& Cpu.ReadData (PINC) == address >> 8
							&& (a.Write ? _xmem.Memory[address] == data : Cpu.Mmio.Data[16] == (byte)~data);
						if (!ok) failures++;
						Assert.That (log, Is.EqualTo (Figure (address, a.Write, data, wait)), where);
						Assert.That (cycles, Is.EqualTo (3UL + (ulong)wait), where + ": cycles");
						Assert.That (Cpu.ReadData (PINC), Is.EqualTo (address >> 8), where + ": A15:8");
						Assert.That (a.Write ? _xmem.Memory[address] : Cpu.Mmio.Data[16], Is.EqualTo (a.Write ? data : (byte)~data), where + ": the byte");
					}
				}
			}
		});
	}
}
