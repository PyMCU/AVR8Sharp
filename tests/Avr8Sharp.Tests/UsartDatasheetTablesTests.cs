using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// The tables of the USART chapter held against the line (fifth datasheet audit of the serial chapters): the examples of
/// UBRRn settings (ATmega328P Tables 20-4 to 20-7, ATmega2560 Tables 22-9 to 22-12, cell for cell the same) on TXD, and
/// the asynchronous operational range (ATmega328P Tables 20-2 and 20-3, ATmega2560 Tables 22-2 and 22-3) on RXD.
/// </summary>
[TestFixture]
public class UsartDatasheetTables
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UBRR0H = 0xc5, UDR0 = 0xc6;

	// fosc, baud, U2Xn, UBRRn, error (%), every cell of the four tables (transcribed from the PDF, identical in both datasheets)
	static readonly string[] Rows = [
		"1000000,2400,0,25,0.2",
		"1000000,2400,1,51,0.2",
		"1843200,2400,0,47,0.0",
		"1843200,2400,1,95,0.0",
		"2000000,2400,0,51,0.2",
		"2000000,2400,1,103,0.2",
		"1000000,4800,0,12,0.2",
		"1000000,4800,1,25,0.2",
		"1843200,4800,0,23,0.0",
		"1843200,4800,1,47,0.0",
		"2000000,4800,0,25,0.2",
		"2000000,4800,1,51,0.2",
		"1000000,9600,0,6,-7.0",
		"1000000,9600,1,12,0.2",
		"1843200,9600,0,11,0.0",
		"1843200,9600,1,23,0.0",
		"2000000,9600,0,12,0.2",
		"2000000,9600,1,25,0.2",
		"1000000,14400,0,3,8.5",
		"1000000,14400,1,8,-3.5",
		"1843200,14400,0,7,0.0",
		"1843200,14400,1,15,0.0",
		"2000000,14400,0,8,-3.5",
		"2000000,14400,1,16,2.1",
		"1000000,19200,0,2,8.5",
		"1000000,19200,1,6,-7.0",
		"1843200,19200,0,5,0.0",
		"1843200,19200,1,11,0.0",
		"2000000,19200,0,6,-7.0",
		"2000000,19200,1,12,0.2",
		"1000000,28800,0,1,8.5",
		"1000000,28800,1,3,8.5",
		"1843200,28800,0,3,0.0",
		"1843200,28800,1,7,0.0",
		"2000000,28800,0,3,8.5",
		"2000000,28800,1,8,-3.5",
		"1000000,38400,0,1,-18.6",
		"1000000,38400,1,2,8.5",
		"1843200,38400,0,2,0.0",
		"1843200,38400,1,5,0.0",
		"2000000,38400,0,2,8.5",
		"2000000,38400,1,6,-7.0",
		"1000000,57600,0,0,8.5",
		"1000000,57600,1,1,8.5",
		"1843200,57600,0,1,0.0",
		"1843200,57600,1,3,0.0",
		"2000000,57600,0,1,8.5",
		"2000000,57600,1,3,8.5",
		"1000000,76800,1,1,-18.6",
		"1843200,76800,0,1,-25.0",
		"1843200,76800,1,2,0.0",
		"2000000,76800,0,1,-18.6",
		"2000000,76800,1,2,8.5",
		"1000000,115200,1,0,8.5",
		"1843200,115200,0,0,0.0",
		"1843200,115200,1,1,0.0",
		"2000000,115200,0,0,8.5",
		"2000000,115200,1,1,8.5",
		"1843200,230400,1,0,0.0",
		"2000000,250000,1,0,0.0",
		"3686400,2400,0,95,0.0",
		"3686400,2400,1,191,0.0",
		"4000000,2400,0,103,0.2",
		"4000000,2400,1,207,0.2",
		"7372800,2400,0,191,0.0",
		"7372800,2400,1,383,0.0",
		"3686400,4800,0,47,0.0",
		"3686400,4800,1,95,0.0",
		"4000000,4800,0,51,0.2",
		"4000000,4800,1,103,0.2",
		"7372800,4800,0,95,0.0",
		"7372800,4800,1,191,0.0",
		"3686400,9600,0,23,0.0",
		"3686400,9600,1,47,0.0",
		"4000000,9600,0,25,0.2",
		"4000000,9600,1,51,0.2",
		"7372800,9600,0,47,0.0",
		"7372800,9600,1,95,0.0",
		"3686400,14400,0,15,0.0",
		"3686400,14400,1,31,0.0",
		"4000000,14400,0,16,2.1",
		"4000000,14400,1,34,-0.8",
		"7372800,14400,0,31,0.0",
		"7372800,14400,1,63,0.0",
		"3686400,19200,0,11,0.0",
		"3686400,19200,1,23,0.0",
		"4000000,19200,0,12,0.2",
		"4000000,19200,1,25,0.2",
		"7372800,19200,0,23,0.0",
		"7372800,19200,1,47,0.0",
		"3686400,28800,0,7,0.0",
		"3686400,28800,1,15,0.0",
		"4000000,28800,0,8,-3.5",
		"4000000,28800,1,16,2.1",
		"7372800,28800,0,15,0.0",
		"7372800,28800,1,31,0.0",
		"3686400,38400,0,5,0.0",
		"3686400,38400,1,11,0.0",
		"4000000,38400,0,6,-7.0",
		"4000000,38400,1,12,0.2",
		"7372800,38400,0,11,0.0",
		"7372800,38400,1,23,0.0",
		"3686400,57600,0,3,0.0",
		"3686400,57600,1,7,0.0",
		"4000000,57600,0,3,8.5",
		"4000000,57600,1,8,-3.5",
		"7372800,57600,0,7,0.0",
		"7372800,57600,1,15,0.0",
		"3686400,76800,0,2,0.0",
		"3686400,76800,1,5,0.0",
		"4000000,76800,0,2,8.5",
		"4000000,76800,1,6,-7.0",
		"7372800,76800,0,5,0.0",
		"7372800,76800,1,11,0.0",
		"3686400,115200,0,1,0.0",
		"3686400,115200,1,3,0.0",
		"4000000,115200,0,1,8.5",
		"4000000,115200,1,3,8.5",
		"7372800,115200,0,3,0.0",
		"7372800,115200,1,7,0.0",
		"3686400,230400,0,0,0.0",
		"3686400,230400,1,1,0.0",
		"4000000,230400,0,0,8.5",
		"4000000,230400,1,1,8.5",
		"7372800,230400,0,1,0.0",
		"7372800,230400,1,3,0.0",
		"3686400,250000,0,0,-7.8",
		"3686400,250000,1,1,-7.8",
		"4000000,250000,0,0,0.0",
		"4000000,250000,1,1,0.0",
		"7372800,250000,0,1,-7.8",
		"7372800,250000,1,3,-7.8",
		"3686400,500000,1,0,-7.8",
		"4000000,500000,1,0,0.0",
		"7372800,500000,0,0,-7.8",
		"7372800,500000,1,1,-7.8",
		"7372800,1000000,1,0,-7.8",
		"8000000,2400,0,207,0.2",
		"8000000,2400,1,416,-0.1",
		"11059200,2400,0,287,0.0",
		"11059200,2400,1,575,0.0",
		"14745600,2400,0,383,0.0",
		"14745600,2400,1,767,0.0",
		"8000000,4800,0,103,0.2",
		"8000000,4800,1,207,0.2",
		"11059200,4800,0,143,0.0",
		"11059200,4800,1,287,0.0",
		"14745600,4800,0,191,0.0",
		"14745600,4800,1,383,0.0",
		"8000000,9600,0,51,0.2",
		"8000000,9600,1,103,0.2",
		"11059200,9600,0,71,0.0",
		"11059200,9600,1,143,0.0",
		"14745600,9600,0,95,0.0",
		"14745600,9600,1,191,0.0",
		"8000000,14400,0,34,-0.8",
		"8000000,14400,1,68,0.6",
		"11059200,14400,0,47,0.0",
		"11059200,14400,1,95,0.0",
		"14745600,14400,0,63,0.0",
		"14745600,14400,1,127,0.0",
		"8000000,19200,0,25,0.2",
		"8000000,19200,1,51,0.2",
		"11059200,19200,0,35,0.0",
		"11059200,19200,1,71,0.0",
		"14745600,19200,0,47,0.0",
		"14745600,19200,1,95,0.0",
		"8000000,28800,0,16,2.1",
		"8000000,28800,1,34,-0.8",
		"11059200,28800,0,23,0.0",
		"11059200,28800,1,47,0.0",
		"14745600,28800,0,31,0.0",
		"14745600,28800,1,63,0.0",
		"8000000,38400,0,12,0.2",
		"8000000,38400,1,25,0.2",
		"11059200,38400,0,17,0.0",
		"11059200,38400,1,35,0.0",
		"14745600,38400,0,23,0.0",
		"14745600,38400,1,47,0.0",
		"8000000,57600,0,8,-3.5",
		"8000000,57600,1,16,2.1",
		"11059200,57600,0,11,0.0",
		"11059200,57600,1,23,0.0",
		"14745600,57600,0,15,0.0",
		"14745600,57600,1,31,0.0",
		"8000000,76800,0,6,-7.0",
		"8000000,76800,1,12,0.2",
		"11059200,76800,0,8,0.0",
		"11059200,76800,1,17,0.0",
		"14745600,76800,0,11,0.0",
		"14745600,76800,1,23,0.0",
		"8000000,115200,0,3,8.5",
		"8000000,115200,1,8,-3.5",
		"11059200,115200,0,5,0.0",
		"11059200,115200,1,11,0.0",
		"14745600,115200,0,7,0.0",
		"14745600,115200,1,15,0.0",
		"8000000,230400,0,1,8.5",
		"8000000,230400,1,3,8.5",
		"11059200,230400,0,2,0.0",
		"11059200,230400,1,5,0.0",
		"14745600,230400,0,3,0.0",
		"14745600,230400,1,7,0.0",
		"8000000,250000,0,1,0.0",
		"8000000,250000,1,3,0.0",
		"11059200,250000,0,2,-7.8",
		"11059200,250000,1,5,-7.8",
		"14745600,250000,0,3,-7.8",
		"14745600,250000,1,6,5.3",
		"8000000,500000,0,0,0.0",
		"8000000,500000,1,1,0.0",
		"11059200,500000,1,2,-7.8",
		"14745600,500000,0,1,-7.8",
		"14745600,500000,1,3,-7.8",
		"8000000,1000000,1,0,0.0",
		"14745600,1000000,0,0,-7.8",
		"14745600,1000000,1,1,-7.8",
		"16000000,2400,0,416,-0.1",
		"16000000,2400,1,832,0.0",
		"18432000,2400,0,479,0.0",
		"18432000,2400,1,959,0.0",
		"20000000,2400,0,520,0.0",
		"20000000,2400,1,1041,0.0",
		"16000000,4800,0,207,0.2",
		"16000000,4800,1,416,-0.1",
		"18432000,4800,0,239,0.0",
		"18432000,4800,1,479,0.0",
		"20000000,4800,0,259,0.2",
		"20000000,4800,1,520,0.0",
		"16000000,9600,0,103,0.2",
		"16000000,9600,1,207,0.2",
		"18432000,9600,0,119,0.0",
		"18432000,9600,1,239,0.0",
		"20000000,9600,0,129,0.2",
		"20000000,9600,1,259,0.2",
		"16000000,14400,0,68,0.6",
		"16000000,14400,1,138,-0.1",
		"18432000,14400,0,79,0.0",
		"18432000,14400,1,159,0.0",
		"20000000,14400,0,86,-0.2",
		"20000000,14400,1,173,-0.2",
		"16000000,19200,0,51,0.2",
		"16000000,19200,1,103,0.2",
		"18432000,19200,0,59,0.0",
		"18432000,19200,1,119,0.0",
		"20000000,19200,0,64,0.2",
		"20000000,19200,1,129,0.2",
		"16000000,28800,0,34,-0.8",
		"16000000,28800,1,68,0.6",
		"18432000,28800,0,39,0.0",
		"18432000,28800,1,79,0.0",
		"20000000,28800,0,42,0.9",
		"20000000,28800,1,86,-0.2",
		"16000000,38400,0,25,0.2",
		"16000000,38400,1,51,0.2",
		"18432000,38400,0,29,0.0",
		"18432000,38400,1,59,0.0",
		"20000000,38400,0,32,-1.4",
		"20000000,38400,1,64,0.2",
		"16000000,57600,0,16,2.1",
		"16000000,57600,1,34,-0.8",
		"18432000,57600,0,19,0.0",
		"18432000,57600,1,39,0.0",
		"20000000,57600,0,21,-1.4",
		"20000000,57600,1,42,0.9",
		"16000000,76800,0,12,0.2",
		"16000000,76800,1,25,0.2",
		"18432000,76800,0,14,0.0",
		"18432000,76800,1,29,0.0",
		"20000000,76800,0,15,1.7",
		"20000000,76800,1,32,-1.4",
		"16000000,115200,0,8,-3.5",
		"16000000,115200,1,16,2.1",
		"18432000,115200,0,9,0.0",
		"18432000,115200,1,19,0.0",
		"20000000,115200,0,10,-1.4",
		"20000000,115200,1,21,-1.4",
		"16000000,230400,0,3,8.5",
		"16000000,230400,1,8,-3.5",
		"18432000,230400,0,4,0.0",
		"18432000,230400,1,9,0.0",
		"20000000,230400,0,4,8.5",
		"20000000,230400,1,10,-1.4",
		"16000000,250000,0,3,0.0",
		"16000000,250000,1,7,0.0",
		"18432000,250000,0,4,-7.8",
		"18432000,250000,1,8,2.4",
		"20000000,250000,0,4,0.0",
		"20000000,250000,1,9,0.0",
		"16000000,500000,0,1,0.0",
		"16000000,500000,1,3,0.0",
		"18432000,500000,1,4,-7.8",
		"20000000,500000,1,4,0.0",
		"16000000,1000000,0,0,0.0",
		"16000000,1000000,1,1,0.0",
	];

	static readonly double[] Foscs = [1e6, 1.8432e6, 2e6, 3.6864e6, 4e6, 7.3728e6, 8e6, 11.0592e6, 14.7456e6, 16e6, 18.432e6, 20e6];

	static IEnumerable<TestCaseData> Cells ()
	{
		var i = 0;
		foreach (var row in Rows) {
			var f = row.Split (',');
			// The ATmega2560 takes the rows in turn on its four USARTs
			yield return new TestCaseData (i++ % 5, double.Parse (f[0]), double.Parse (f[1]), f[2] == "1", int.Parse (f[3]), double.Parse (f[4], System.Globalization.CultureInfo.InvariantCulture))
				.SetName ($"Cell_{f[0]}Hz_{f[1]}bps_U2X{f[2]}_UBRR{f[3]}_Usart{(i - 1) % 5}");
		}
		// The Max. row: "UBRRn = 0, Error = 0.0%", fosc / 16 and with U2Xn fosc / 8
		foreach (var fosc in Foscs) {
			yield return new TestCaseData (i++ % 5, fosc, fosc / 16, false, 0, 0.0).SetName ($"Max_{fosc}Hz_U2X0_Usart{(i - 1) % 5}");
			yield return new TestCaseData (i++ % 5, fosc, fosc / 8, true, 0, 0.0).SetName ($"Max_{fosc}Hz_U2X1_Usart{(i - 1) % 5}");
		}
	}

	// 0: the ATmega328P's USART0; 1 to 4: the ATmega2560's USART0 to USART3
	static (UsartConfig Config, GpioPortConfig Port) Usart (int which) => which switch {
		0 => (UsartPeripheral.Usart0Config, GpioPort.PortDConfig),
		1 => (UsartPeripheral.Mega2560Usart0Config, GpioPort.Mega2560PortEConfig),
		2 => (UsartPeripheral.Mega2560Usart1Config, GpioPort.Mega2560PortDConfig),
		3 => (UsartPeripheral.Mega2560Usart2Config, GpioPort.Mega2560PortHConfig),
		_ => (UsartPeripheral.Mega2560Usart3Config, GpioPort.Mega2560PortJConfig),
	};

	[TestCaseSource (nameof (Cells))]
	[Description ("ATmega328P 20.10 Examples of Baud Rate Setting, Tables 20-4 to 20-7 (ATmega2560 22.11, Tables 22-9 to 22-12): each cell " +
	              "gives the UBRRn for a baud rate at fosc with U2Xn, and \"Error[%] = (BaudRate Closest Match / BaudRate - 1) x 100%\". " +
	              "With that UBRRn (UBRRnH written for values above 255) and U2Xn, 0x55 is sent; the bit time measured on TXD is " +
	              "16 (UBRRn + 1) cycles, 8 (UBRRn + 1) with U2Xn, and fosc over it gives the baud rate with the tabulated error")]
	public void UbrrExamplesOnTxd (int which, double fosc, double baud, bool u2x, int ubrr, double error)
	{
		var (config, portConfig) = Usart (which);
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var port = new GpioPort (cpu, portConfig);
		var usart = new UsartPeripheral (cpu, config, (uint)fosc);
		cpu.WriteData (config.UBRRH, (byte)(ubrr >> 8));
		cpu.WriteData (config.UBRRL, (byte)ubrr);
		cpu.WriteData (config.UCSRA, (byte)(u2x ? 0x02 : 0));
		cpu.WriteData (config.UCSRB, 0x08);
		var edges = new List<ulong> ();
		port.AddPinInputListener (config.TxdPin, _ => edges.Add (cpu.Cycles));
		cpu.WriteData (config.UDR, 0x55);
		var expected = (ulong)((u2x ? 8 : 16) * (ubrr + 1));
		for (var c = 0UL; c < 4 * expected + 64 && edges.Count < 3; c++) {
			cpu.Cycles++;
			cpu.Tick ();
		}
		Assert.That (edges, Has.Count.EqualTo (3), "start bit, bit 0 and bit 1 of 0x55 on TXD");
		var bit = edges[1] - edges[0];
		var measured = Math.Round ((fosc / bit / baud - 1) * 100, 1);
		Assert.Multiple (() => {
			Assert.That (bit, Is.EqualTo (expected));
			Assert.That (edges[2] - edges[1], Is.EqualTo (expected));
			Assert.That (measured, Is.EqualTo (error).Within (0.051), "the tabulated error");
			Assert.That ((double)usart.BaudRate, Is.EqualTo (fosc / expected).Within (1.0));
		});
	}

	// Tables 20-2 and 20-3: D, Rslow (%), Rfast (%)
	static readonly (int D, double Slow, double Fast)[] Normal = [(5, 93.20, 106.67), (6, 94.12, 105.79), (7, 94.81, 105.11), (8, 95.36, 104.58), (9, 95.81, 104.14), (10, 96.17, 103.78)];
	static readonly (int D, double Slow, double Fast)[] Double = [(5, 94.12, 105.66), (6, 94.92, 104.92), (7, 95.52, 104.35), (8, 96.00, 103.90), (9, 96.39, 103.53), (10, 96.70, 103.23)];

	const int P = 50; // UBRR0 = 49: a sample every 50 cycles

	// A frame of D zero bits (data and even parity) on RXD at ratio (incoming rate / receiver rate), its start bit falling
	// phase cycles after a tick of the generator; with nextStart the line falls again right after the stop bit
	static (int Ucsra, int Data) Receive (int d, bool u2x, double ratio, int phase, bool nextStart)
	{
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		port.SetPinValue (0, true);
		var (ucsrc, ucsz2) = d switch {
			5 => (0x00, 0), 6 => (0x02, 0), 7 => (0x04, 0), 8 => (0x06, 0), 9 => (0x26, 0), _ => (0x26, 0x04),
		};
		cpu.WriteData (UCSR0C, (byte)ucsrc);
		cpu.WriteData (UCSR0A, (byte)(u2x ? 0x02 : 0));
		cpu.WriteData (UBRR0L, P - 1);
		cpu.WriteData (UCSR0B, (byte)(0x10 | ucsz2));
		var s = u2x ? 8 : 16;
		var bit = s * P / ratio;
		var e0 = 20UL * P + (ulong)phase;
		port.SetPinValue (0, false, e0);
		port.SetPinValue (0, true, e0 + (ulong)Math.Round ((d + 1) * bit));
		if (nextStart) port.SetPinValue (0, false, e0 + (ulong)Math.Round ((d + 2) * bit));
		var end = e0 + (ulong)((d + 3) * s * P);
		while (cpu.Cycles < end) {
			cpu.Cycles++;
			cpu.Tick ();
		}
		var ucsra = cpu.Mmio.Data[UCSR0A];
		return (ucsra, (ucsra & 0x80) != 0 ? cpu.ReadData (UDR0) : -1);
	}

	static IEnumerable<TestCaseData> Ranges ()
	{
		foreach (var (d, slow, fast) in Normal) yield return new TestCaseData (d, false, slow, fast).SetName ($"Normal_D{d}");
		foreach (var (d, slow, fast) in Double) yield return new TestCaseData (d, true, slow, fast).SetName ($"DoubleSpeed_D{d}");
	}

	[TestCaseSource (nameof (Ranges))]
	[Description ("ATmega328P 20.8.3 Asynchronous Operational Range, Tables 20-2 and 20-3 (ATmega2560 22.8.3, Tables 22-2 and 22-3, the " +
	              "same values): \"Rslow is the ratio of the slowest incoming data rate that can be accepted in relation to the receiver " +
	              "baud rate. Rfast is the ratio of the fastest incoming data rate that can be accepted\". A frame of D bits (character " +
	              "size and parity) at the tabulated Rslow and Rfast, 0.2 points inside, is received without error at every phase of " +
	              "its start bit against the sample clock; the fast one is followed at once by the next start bit, the slow one has a " +
	              "zero last bit before its stop bit")]
	public void FramesAtTheTabulatedLimitsAreAccepted (int d, bool u2x, double slow, double fast)
	{
		var failures = new List<string> ();
		for (var phase = 0; phase < P; phase++) {
			var (aSlow, dataSlow) = Receive (d, u2x, (slow + 0.2) / 100, phase, false);
			var (aFast, dataFast) = Receive (d, u2x, (fast - 0.2) / 100, phase, true);
			if ((aSlow & 0x9C) != 0x80 || dataSlow != 0) failures.Add ($"slow phase {phase}: UCSR0A {aSlow:X2} data {dataSlow}");
			if ((aFast & 0x9C) != 0x80 || dataFast != 0) failures.Add ($"fast phase {phase}: UCSR0A {aFast:X2} data {dataFast}");
		}
		Assert.That (failures, Is.Empty);
	}

	[TestCaseSource (nameof (Ranges))]
	[Description ("Beyond the range: 20.8.2 \"The same majority voting is done to the stop bit as done for the other bits in the frame. If " +
	              "the stop bit is registered to have a logic 0 value, the Frame Error (FEn) Flag will be set\". A frame 0.3 points faster " +
	              "than Rfast, its stop bit cut short by the next start bit, has FE set at some phase; so has a slow frame 0.3 points " +
	              "beyond the point where the middle voting sample of its stop bit (SM) falls in the last data bit at the worst phase, " +
	              "(D + 1) S / ((D + 1) S + SM - 1)")]
	public void FramesBeyondTheLimitsHaveAFrameError (int d, bool u2x, double slow, double fast)
	{
		var s = u2x ? 8 : 16;
		var sm = u2x ? 5 : 9;
		var majority = 100.0 * (d + 1) * s / ((d + 1) * s + sm - 1);
		var fe = (false, false);
		for (var phase = 0; phase < P; phase++) {
			if ((Receive (d, u2x, (majority - 0.3) / 100, phase, false).Ucsra & 0x10) != 0) fe.Item1 = true;
			if ((Receive (d, u2x, (fast + 0.3) / 100, phase, true).Ucsra & 0x10) != 0) fe.Item2 = true;
		}
		Assert.That (fe, Is.EqualTo ((true, true)));
	}

	[TestCaseSource (nameof (Ranges))]
	[Description ("Between the two slow limits: Equation 1 takes SF, the first voting sample, so Rslow asks for all three samples of the " +
	              "stop bit inside it, while 20.8.2 decides by majority (\"If two or all three samples have high levels, the received bit " +
	              "is registered to be a logic 1\"). A slow frame halfway between Rslow and (D + 1) S / ((D + 1) S + SM - 1) is " +
	              "received without error at every phase: the emulator follows the majority vote")]
	public void SlowFramesBetweenRslowAndTheMajorityLimitAreAccepted (int d, bool u2x, double slow, double fast)
	{
		var s = u2x ? 8 : 16;
		var sm = u2x ? 5 : 9;
		var majority = 100.0 * (d + 1) * s / ((d + 1) * s + sm - 1);
		var ratio = (majority + slow) / 2;
		var failures = new List<int> ();
		for (var phase = 0; phase < P; phase++) {
			var (a, data) = Receive (d, u2x, ratio / 100, phase, false);
			if ((a & 0x9C) != 0x80 || data != 0) failures.Add (phase);
		}
		Assert.That (failures, Is.Empty);
	}
	[TestCase (false, Description = "Normal speed: the next start bit falls one cycle after sample 10 of the stop bit, point (A)")]
	[TestCase (true, Description = "Double speed: the next start bit falls one cycle after sample 6 of the stop bit, point (B)")]
	[Description ("ATmega328P 20.8.2, Figure 20-7 (ATmega2560 22.8.2, Figure 22-7): \"A new high to low transition indicating the start bit of " +
	              "a new frame can come right after the last of the bits used for majority voting. For Normal Speed mode, the first low " +
	              "level sample can be at point marked (A) ... For Double Speed mode the first low level must be delayed to (B)\". Two " +
	              "8N1 frames, 0x00 then 0x5A, the second starting one cycle after the last voting sample of the first one's stop bit: " +
	              "both are received, without a frame error")]
	public void NextStartBitRightAfterTheLastVotingSample (bool u2x)
	{
		var cpu = new AvrCpu (new ushort[1024], 8192);
		var port = new GpioPort (cpu, GpioPort.PortDConfig);
		_ = new UsartPeripheral (cpu, UsartPeripheral.Usart0Config, 16_000_000);
		port.SetPinValue (0, true);
		cpu.WriteData (UCSR0C, 0x06);
		cpu.WriteData (UCSR0A, (byte)(u2x ? 0x02 : 0));
		cpu.WriteData (UBRR0L, P - 1);
		cpu.WriteData (UCSR0B, 0x10);
		var s = u2x ? 8 : 16;
		var e0 = 20UL * P; // on a tick: sample 1 at e0
		var bit = (ulong)(s * P);
		port.SetPinValue (0, false, e0);
		port.SetPinValue (0, true, e0 + 9 * bit); // data 0x00, then the stop bit
		// The last voting sample of the stop bit: sample s/2 + 2 of bit 9, index 9 s + s/2 + 1 after sample 1
		var e1 = e0 + (ulong)((9 * s + s / 2 + 1) * P) + 1;
		var levels = new List<(ulong, bool)> { (e1, false) };
		for (var b = 0; b < 8; b++) levels.Add ((e1 + (ulong)(b + 1) * bit, ((0x5A >> b) & 1) != 0));
		levels.Add ((e1 + 9 * bit, true));
		var last = true;
		foreach (var (at, level) in levels) {
			if (level != last) port.SetPinValue (0, level, at);
			last = level;
		}
		var received = new List<(int, int)> ();
		while (cpu.Cycles < e1 + 12 * bit) {
			cpu.Cycles++;
			cpu.Tick ();
			while ((cpu.Mmio.Data[UCSR0A] & 0x80) != 0) received.Add ((cpu.Mmio.Data[UCSR0A] & 0x1C, cpu.ReadData (UDR0)));
		}
		Assert.That (string.Join (" ", received), Is.EqualTo ("(0, 0) (0, 90)"));
	}
}
