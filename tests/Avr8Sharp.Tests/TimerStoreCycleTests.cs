using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// "The internal data SRAM access is performed in two clkCPU cycles" (ATmega328P 8.3.1, Figure 8-4, "On-chip Data SRAM
/// Access Cycles"): a store computes its address in T1 and writes in T2, a load reads in T2, while OUT and IN make their
/// access in their only cycle. Timer/Counter0 of the ATmega328P is reachable both ways (I/O 0x24 to 0x28, 0x15, 0x23), so
/// a program that writes a register by OUT and one that writes the same value by STS one cycle earlier make their writes
/// on the same cycle and must then behave alike, cycle for cycle: the count read back after every instruction, the flags,
/// the interrupts taken and the compare output edges. The same for IN against LDS. TIMSK0 (0x6E) only STS reaches. The
/// 16-bit timers and Timer/Counter2 are the same code behind registers only STS reaches.
/// </summary>
[TestFixture]
public class TimerStoreCycle
{
	// Each register by its I/O address (OUT, IN) and data address (STS, LDS), and a value to write that changes something
	public static readonly (string Name, int Io, int Value)[] Registers = [
		("TCCR0A", 0x24, -1), ("TCCR0B", 0x25, -2), ("TCNT0", 0x26, 0xf0), ("OCR0A", 0x27, 0x20),
		("OCR0B", 0x28, 0x30), ("TIFR0", 0x15, 0x07), ("GTCCR", 0x23, 0x01),
	];

	// Mode families: TCCR0A, TCCR0B (WGM02 and CS), OCR0A, OCR0B
	// Mode families: TCCR0A, TCCR0B (WGM02 and CS), OCR0A, OCR0B. TCNT0 starts at 0xFA with the clock, so that over the
	// phases the compare matches, the overflow and the prescaler ticks fall on the cycle of the write
	public static readonly (string Name, int A, int B, int OcrA, int OcrB)[] Families = [
		("Normal", 0x00, 0x01, 0x01, 0x04), ("Ctc", 0x42, 0x01, 0x03, 0x01), ("FastPwm", 0xa3, 0x01, 0x01, 0x04),
		("PhaseCorrect", 0xa1, 0x01, 0xfd, 0x02), ("FastPwmOcrTop", 0x23, 0x09, 0x05, 0x02), ("NormalClk8", 0x00, 0x02, 0xfb, 0xfc),
	];

	private static string Program ((string Name, int A, int B, int OcrA, int OcrB) family, int phase, string pair, int value)
	{
		var source = new System.Text.StringBuilder ("        rjmp main\n");
		for (var vector = 1; vector < 26; vector++) source.Append ($".org {vector * 4}\n        reti\n");
		source.Append ($@"
main:   ldi r16, 0xff
        out 0x0a, r16           ; DDRD: OC0A and OC0B outputs
        ldi r16, {family.OcrA}
        out 0x27, r16
        ldi r16, {family.OcrB}
        out 0x28, r16
        ldi r16, {family.A}
        out 0x24, r16
        ldi r16, 0xfa
        out 0x26, r16           ; TCNT0
        ldi r16, 0x07
        sts 0x6e, r16           ; TIMSK0
        ldi r16, {family.B}
        out 0x25, r16
        ldi r16, {value}
");
		for (var i = 0; i < phase; i++) source.Append ("        nop\n");
		source.Append (pair);
		source.Append ("        sei\n");
		for (var i = 0; i < 600; i++) source.Append ("        nop\n");
		source.Append ("hang:   rjmp hang\n");
		return source.ToString ();
	}

	// Steps the program; from the end of the pair on, logs after every instruction the cycle, TCNT0, TIFR0, r17, the
	// interrupt taken if any, and every change of PD5 and PD6
	private static List<string> Run (string source, int instructionsBeforeLog, bool eager)
	{
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 2048);
		var portD = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new GpioPort (cpu, GpioPort.PortBConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Timer0Config) { EagerScheduling = eager };
		var log = new List<string> ();
		var logging = false;
		portD.AddListener ((value, _) => { if (logging) log.Add ($"{cpu.Cycles} PORTD {value & 0x60:X2}"); });
		var decoder = new NativeLutDecoder ();
		for (var i = 0; cpu.Cycles < 640; i++) {
			if (i == instructionsBeforeLog) logging = true;
			decoder.Decode (cpu);
			var pc = cpu.Pc;
			cpu.Tick ();
			if (!logging) continue;
			log.Add ($"{cpu.Cycles} TCNT0 {cpu.ReadData (0x46):X2} TIFR0 {cpu.Mmio.Data[0x35]:X2} r17 {cpu.Mmio.Data[17]:X2}" +
			         (cpu.Pc != pc ? $" interrupt {cpu.Pc}" : ""));
		}
		return log;
	}

	private static int ValueFor ((string Name, int Io, int Value) register, (string Name, int A, int B, int OcrA, int OcrB) family) =>
		register.Value switch {
			-1 => family.A ^ 0xc0,                                             // another compare output mode
			-2 => (family.B & ~7) | ((family.B & 7) == 1 ? 2 : 1),             // the other prescaler
			_ => register.Value,
		};

	public static IEnumerable<TestCaseData> Cases ()
	{
		foreach (var family in Families)
			foreach (var register in Registers)
				yield return new TestCaseData (family.Name, register.Name).SetName ($"{family.Name}_{register.Name}");
	}

	// The reset jump and the setup are 16 instructions; then the phase, then the pair: NOP and OUT (or IN), or STS (or LDS)
	[TestCaseSource (nameof (Cases))]
	public void OutAndStsOneCycleEarlierBehaveAlike (string familyName, string registerName)
	{
		var family = Families.First (f => f.Name == familyName);
		var register = Registers.First (r => r.Name == registerName);
		var value = ValueFor (register, family);
		// With the count event on every timer clock as with the lazy schedule: the clock of the write's own cycle is counted
		// before the write either way
		foreach (var eager in new[] { false, true })
		for (var phase = 0; phase < 9; phase++) {
			var viaOut = Run (Program (family, phase, $"        nop\n        out 0x{register.Io:x2}, r16\n", value), 16 + phase + 2, eager);
			var viaSts = Run (Program (family, phase, $"        sts 0x{register.Io + 0x20:x2}, r16\n", value), 16 + phase + 1, eager);
			Assert.That (viaSts, Is.EqualTo (viaOut), $"write, phase {phase}, {(eager ? "per clock" : "lazy")}");

			var viaIn = Run (Program (family, phase, $"        nop\n        in r17, 0x{register.Io:x2}\n", value), 16 + phase + 2, eager);
			var viaLds = Run (Program (family, phase, $"        lds r17, 0x{register.Io + 0x20:x2}\n", value), 16 + phase + 1, eager);
			Assert.That (viaLds, Is.EqualTo (viaIn), $"read, phase {phase}, {(eager ? "per clock" : "lazy")}");
		}
	}
}
