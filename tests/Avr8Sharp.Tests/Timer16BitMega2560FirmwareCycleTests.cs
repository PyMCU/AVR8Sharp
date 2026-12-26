using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega2560 chapters 17 (Timer/Counter1, 3, 4 and 5) and 19 (Output Compare Modulator), the statements that give a
/// clock cycle, pinned with firmware on each 16-bit timer. Every TCNTn, OCRnx, ICRn and TCCRnx is in the extended I/O
/// space, reached only by STS and LDS, which access it in their second cycle; TIFR1, 3, 4 and 5, PORTB, PIND and PORTE are
/// reached by OUT and IN as well, PORTH and PORTL only by STS.
/// </summary>
[TestFixture]
public class Timer16BitMega2560FirmwareCycle
{
	private static byte[] Run (string body)
	{
		var source = "        rjmp main\n.org 0x100\nmain:\n" + body + "hang:   rjmp hang\n";
		var cpu = new AvrCpu (new AsmProgram (source).Compile ().Program, 8192);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortBConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortDConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortEConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortHConfig);
		_ = new GpioPort (cpu, GpioPort.Mega2560PortLConfig);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer0Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer1Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer3Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer4Config);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer5Config);
		var decoder = new NativeLutDecoder ();
		for (var i = 0; i < 300; i++) { decoder.Decode (cpu); cpu.Tick (); }
		return cpu.Mmio.Data[20..28];
	}

	private static string Nops (int n) => string.Concat (Enumerable.Repeat ("        nop\n", n));

	// The registers of Timer/Countern and its pins (17.11, Table 13-x pin descriptions)
	private sealed record T (int Tcnt, int Ocra, int Ocrc, int Icr, int Tccrb, int TifrIo,
		int IcpPort, int IcpDdr, int IcpBit, int TPort, int TDdr, int TBit);

	private static readonly Dictionary<int, T> Timers = new () {
		[1] = new T (0x84, 0x88, 0x8c, 0x86, 0x81, 0x16, 0x2b, 0x2a, 4, 0x2b, 0x2a, 6),          // ICP1 PD4, T1 PD6
		[3] = new T (0x94, 0x98, 0x9c, 0x96, 0x91, 0x18, 0x2e, 0x2d, 7, 0x2e, 0x2d, 6),          // ICP3 PE7, T3 PE6
		[4] = new T (0xa4, 0xa8, 0xac, 0xa6, 0xa1, 0x19, 0x10b, 0x10a, 0, 0x102, 0x101, 7),      // ICP4 PL0, T4 PH7
		[5] = new T (0x124, 0x128, 0x12c, 0x126, 0x121, 0x1a, 0x10b, 0x10a, 1, 0x10b, 0x10a, 2), // ICP5 PL1, T5 PL2
	};

	private static string Sts (int address, string reg) => $"        sts 0x{address:x3}, {reg}\n";

	private static string WriteTcnt (T t, int value) =>
		$"        ldi r17, 0x{value >> 8:x2}\n        ldi r16, 0x{value & 0xff:x2}\n" + Sts (t.Tcnt + 1, "r17") + Sts (t.Tcnt, "r16");

	private static string FourTifrIns (T t) => string.Concat (Enumerable.Range (20, 4).Select (r => $"        in r{r}, 0x{t.TifrIo:x2}\n"));

	[TestCase (1, 0x00ff, 3)]
	[TestCase (1, 0x0100, 0)]
	[TestCase (3, 0x00ff, 3)]
	[TestCase (3, 0x0100, 0)]
	[TestCase (4, 0x00ff, 3)]
	[TestCase (4, 0x0100, 0)]
	[TestCase (5, 0x00ff, 3)]
	[TestCase (5, 0x0100, 0)]
	[Description ("17.7: \"A match will set the Output Compare Flag (OCFnx) at the next timer clock cycle\" (Figure 17-10), 17.11: " +
	              "OCFnC \"is set in the timer clock cycle after the counter (TCNTn) value matches the Output Compare Register C\", " +
	              "and 17.7.2: \"All CPU writes to the TCNTn Register will block any compare match that occurs in the next timer " +
	              "clock cycle\". OCRnA = OCRnC = 0x100 at clk/1, TCNTn written by STS in cycle C: 0xFF sets OCFnA and OCFnC with " +
	              "the clock of C + 3 (IN TIFRn), 0x100 sets neither")]
	public void OcfnAAndCOnTheClockThatLeavesTheirOcrAndTheBlockOfTheWrite (int n, int tcnt, int firstSet)
	{
		var t = Timers[n];
		var r = Run ("        ldi r16, 1\n" + Sts (t.Ocra + 1, "r16") + "        ldi r16, 0\n" + Sts (t.Ocra, "r16") + Sts (t.Ocrc, "r16") +
		             "        ldi r16, 1\n" + Sts (t.Tccrb, "r16") + $"        ldi r16, 0xff\n        out 0x{t.TifrIo:x2}, r16\n" +
		             WriteTcnt (t, tcnt) + FourTifrIns (t));
		var expected = Enumerable.Range (1, 4).Select (k => firstSet != 0 && k >= firstSet ? 0x0a : 0).ToArray ();
		Assert.That (r[..4].Select (b => b & 0x0a), Is.EqualTo (expected), "OCFnA and OCFnC by IN in C + 1 .. C + 4");
	}

	[TestCase (1, false)]
	[TestCase (1, true)]
	[TestCase (3, false)]
	[TestCase (3, true)]
	[TestCase (4, false)]
	[TestCase (4, true)]
	[TestCase (5, false)]
	[TestCase (5, true)]
	[Description ("17.6.1: \"An input capture can be triggered by software by controlling the port of the ICPn pin\", sampled \"using " +
	              "the same technique as for the Tn pin\" (Figure 18-1, \"2.5 to 3.5 system clock cycles\", taken as 3) and, with " +
	              "ICNCn, \"additional four system clock cycles of delay\"; 17.6: \"The Input Capture Flag (ICFn) is set at the same " +
	              "system clock as the TCNTn value is copied into ICRn\". TCNTn = 0 written in C0, the ICPn pin raised by STS in " +
	              "C = C0 + 3: ICFn reads set by IN from C + 4 (C + 8), ICRn = 6 (10)")]
	public void IcpnCaptureFromTheFirmwaresPortWrite (int n, bool icnc)
	{
		var t = Timers[n];
		var r = Run ($"        ldi r16, 0x{1 << t.IcpBit:x2}\n" + Sts (t.IcpDdr, "r16") + $"        ldi r16, 0x{(icnc ? 0xc1 : 0x41):x2}\n" +
		             Sts (t.Tccrb, "r16") + Nops (10) + $"        ldi r18, 0x{1 << t.IcpBit:x2}\n        ldi r19, 0xff\n" + WriteTcnt (t, 0) +
		             $"        out 0x{t.TifrIo:x2}, r19\n" + Sts (t.IcpPort, "r18") + Nops (icnc ? 4 : 0) + FourTifrIns (t) +
		             $"        lds r24, 0x{t.Icr:x3}\n        lds r25, 0x{t.Icr + 1:x3}\n");
		Assert.Multiple (() => {
			Assert.That (r[..4].Select (b => b & 0x20), Is.EqualTo (new[] { 0, 0, 0, 0x20 }), "ICFn by IN in the four cycles up to the capture");
			Assert.That (r[4] | r[5] << 8, Is.EqualTo (icnc ? 10 : 6), "ICRn");
		});
	}

	[TestCase (1, 1, 0)]
	[TestCase (1, 2, 1)]
	[TestCase (3, 1, 0)]
	[TestCase (3, 2, 1)]
	[TestCase (4, 1, 0)]
	[TestCase (4, 2, 1)]
	[TestCase (5, 1, 0)]
	[TestCase (5, 2, 1)]
	[Description ("Table 17-6, CSn2:0 = 7 \"External clock source on Tn pin. Clock on rising edge\", and \"transitions on the Tn " +
	              "pin will clock the counter even if the pin is configured as an output\": the Tn pin raised by STS in cycle C " +
	              "counts on C + 4 (Figure 18-1, taken as 3 cycles from the pin): LDS TCNTnL reading in C + 3 finds 0, in C + 4 " +
	              "finds 1")]
	public void TnEdgeFromTheFirmwaresPortWrite (int n, int nops, int expected)
	{
		var t = Timers[n];
		var r = Run ($"        ldi r16, 0x{1 << t.TBit:x2}\n" + Sts (t.TDdr, "r16") + "        ldi r16, 7\n" + Sts (t.Tccrb, "r16") + Nops (6) +
		             $"        ldi r18, 0x{1 << t.TBit:x2}\n" + Sts (t.TPort, "r18") + Nops (nops) + $"        lds r20, 0x{t.Tcnt:x3}\n");
		Assert.That (r[0], Is.EqualTo (expected));
	}

	[TestCase (false, TestName = "Portb7ByOutSwitchesTheModulationAtTheLanding")]
	[TestCase (true, TestName = "Portb7ByStsSwitchesTheModulationAtTheLanding")]
	[Description ("19.2: \"When both OC1C and OC0A are enabled at the same time, the modulator is automatically enabled\" and \"the " +
	              "type of modulation (logical AND or OR) can be selected by the PORTB7 Register\" (Figure 19-2, a gate after the " +
	              "PORTB7 flip-flop). OC0A = 1 (FOC0A with COM0A1:0 = 3), OC1C = 0 (COM1C1:0 = 2), PORTB7 = 0: AND, PB7 low. " +
	              "PORTB7 written 1 in cycle C makes it OR at the landing: PINB7 reads 0 in C + 1 and 1 from C + 2, as any pin a " +
	              "PORTB write moves (Figure 13-4)")]
	public void Portb7SwitchesTheModulationAtTheLanding (bool sts)
	{
		var write = sts ? "        sts 0x25, r18\n" : "        nop\n        out 0x05, r18\n";
		var r = Run ("        ldi r16, 0x80\n        out 0x04, r16\n        ldi r16, 0xc0\n        out 0x24, r16\n" +
		             "        ldi r16, 0x80\n        out 0x25, r16\n        ldi r16, 0x08\n        sts 0x80, r16\n        ldi r18, 0x80\n" +
		             "        in r22, 0x03\n" + write + "        in r20, 0x03\n        in r21, 0x03\n");
		Assert.Multiple (() => {
			Assert.That (r[2] & 0x80, Is.Zero, "AND of OC0A = 1 and OC1C = 0");
			Assert.That (r[..2].Select (b => b & 0x80), Is.EqualTo (new[] { 0, 0x80 }), "IN PINB in C + 1 and C + 2");
		});
	}

	[TestCase (false, TestName = "Oc0aForcedByOutPassesTheModulatorWithoutDelay")]
	[TestCase (true, TestName = "Oc1cForcedByStsPassesTheModulatorWithoutDelay")]
	[Description ("Figure 19-3 (PB7 changes on the clock edge on which OC0A changes) and Figure 19-2 (the modulator is gates " +
	              "between the OC0A and OC1C flip-flops and the pin): with PORTB7 = 1 (OR), OC0A and OC1C both 0 and both enabled " +
	              "in toggle mode, a FOC0A by OUT TCCR0B (or FOC1C by STS TCCR1C) in cycle C moves PB7 at the landing, read by " +
	              "IN PINB from C + 2 as an OC0A or OC1C alone would be")]
	public void ForcedInputPassesTheModulatorWithoutDelay (bool oc1c)
	{
		var force = oc1c ? "        ldi r18, 0x20\n        sts 0x82, r18\n" : "        ldi r18, 0x80\n        out 0x25, r18\n";
		var r = Run ("        ldi r16, 0x80\n        out 0x04, r16\n        out 0x05, r16\n        ldi r16, 0x40\n        out 0x24, r16\n" +
		             "        ldi r16, 0x04\n        sts 0x80, r16\n        in r22, 0x03\n" + force + "        in r20, 0x03\n        in r21, 0x03\n");
		Assert.Multiple (() => {
			Assert.That (r[2] & 0x80, Is.Zero, "OR of OC0A = 0 and OC1C = 0");
			Assert.That (r[..2].Select (b => b & 0x80), Is.EqualTo (new[] { 0, 0x80 }), "IN PINB in C + 1 and C + 2");
		});
	}
}
