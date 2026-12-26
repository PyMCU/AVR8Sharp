using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The Arduino Uno's Optiboot running on an emulated ATmega328P: avrdude's side of the STK500
/// protocol is played over USART0, the bootloader programs a blink sketch with SPM, and after
/// leaving programming mode it starts the sketch through a watchdog reset.
/// </summary>
[TestFixture]
public class Bootloader
{
	// optiboot_atmega328.hex from the Arduino AVR core (bootloaders/optiboot), loaded at 0x7E00
	private const string OptibootHex = @"
:107E0000112484B714BE81FFF0D085E080938100F7
:107E100082E08093C00088E18093C10086E0809377
:107E2000C20080E18093C4008EE0C9D0259A86E02C
:107E300020E33CEF91E0309385002093840096BBD3
:107E4000B09BFECF1D9AA8958150A9F7CC24DD24C4
:107E500088248394B5E0AB2EA1E19A2EF3E0BF2EE7
:107E6000A2D0813461F49FD0082FAFD0023811F036
:107E7000013811F484E001C083E08DD089C08234E0
:107E800011F484E103C0853419F485E0A6D080C0E4
:107E9000853579F488D0E82EFF2485D0082F10E0AE
:107EA000102F00270E291F29000F111F8ED06801E7
:107EB0006FC0863521F484E090D080E0DECF843638
:107EC00009F040C070D06FD0082F6DD080E0C81688
:107ED00080E7D80618F4F601B7BEE895C0E0D1E017
:107EE00062D089930C17E1F7F0E0CF16F0E7DF06D8
:107EF00018F0F601B7BEE89568D007B600FCFDCFD4
:107F0000A601A0E0B1E02C9130E011968C91119780
:107F100090E0982F8827822B932B1296FA010C0160
:107F200087BEE89511244E5F5F4FF1E0A038BF0790
:107F300051F7F601A7BEE89507B600FCFDCF97BE46
:107F4000E89526C08437B1F42ED02DD0F82E2BD052
:107F50003CD0F601EF2C8F010F5F1F4F84911BD097
:107F6000EA94F801C1F70894C11CD11CFA94CF0C13
:107F7000D11C0EC0853739F428D08EE10CD085E9AC
:107F80000AD08FE07ACF813511F488E018D01DD067
:107F900080E101D065CF982F8091C00085FFFCCF94
:107FA0009093C60008958091C00087FFFCCF809118
:107FB000C00084FD01C0A8958091C6000895E0E648
:107FC000F0E098E1908380830895EDDF803219F02E
:107FD00088E0F5DFFFCF84E1DECF1F93182FE3DFCA
:107FE0001150E9F7F2DF1F91089580E0E8DFEE27F6
:047FF000FF270994CA
:027FFE00040479
:0400000300007E007B
:00000001FF
";

	// avr-gcc 8 -Os -mmcu=atmega328p: DDRB |= _BV(5); for (;;) { PORTB ^= _BV(5); _delay_ms(1); }
	private const string BlinkHex = @"
:100000000C9434000C943E000C943E000C943E0082
:100010000C943E000C943E000C943E000C943E0068
:100020000C943E000C943E000C943E000C943E0058
:100030000C943E000C943E000C943E000C943E0048
:100040000C943E000C943E000C943E000C943E0038
:100050000C943E000C943E000C943E000C943E0028
:100060000C943E000C943E0011241FBECFEFD8E04C
:10007000DEBFCDBF0E9440000C944C000C940000E9
:10008000259A90E285B1892785B9EFE9FFE031979C
:0C009000F1F700C00000F6CFF894FFCF9D
:00000001FF
";

	private const byte StkOk = 0x10;
	private const byte StkInSync = 0x14;
	private const byte CrcEop = 0x20;
	private const int PageBytes = 128;

	private AvrRunner _runner = null!;
	private UsartPeripheral _usart = null!;
	private readonly List<byte> _received = [];

	private byte[] Transact (int replyLength, params byte[] command)
	{
		_received.Clear ();
		foreach (var b in command) {
			var deadline = _runner.Cpu.Cycles + 1_000_000;
			while (!_usart.WriteByte (b)) {
				_runner.Run (100);
				if (_runner.Cpu.Cycles > deadline) Assert.Fail ($"the USART did not take byte 0x{b:X2}");
			}
		}
		var replyDeadline = _runner.Cpu.Cycles + 4_000_000;
		while (_received.Count < replyLength) {
			_runner.Run (1000);
			if (_runner.Cpu.Cycles > replyDeadline)
				Assert.Fail ($"command 0x{command[0]:X2}: {_received.Count} of {replyLength} reply bytes");
		}
		return _received.ToArray ();
	}

	[Test (Description = "Optiboot programs a sketch sent with the STK500 protocol, reads it back and starts it through a watchdog reset")]
	public void Optiboot_Programs_And_Starts_A_Sketch ()
	{
		_runner = AvrBuilder.Create (0x8000, 2048)
			.AddGpioPort (GpioPort.PortBConfig, out var portB)
			.AddTimer (TimerPeripheral.Timer0Config, out _)
			.AddTimer (TimerPeripheral.Timer1Config, out _)
			.AddTimer (TimerPeripheral.Timer2Config, out _)
			.AddUsart (UsartPeripheral.Usart0Config, out _usart)
			.Build ();
		var cpu = _runner.Cpu;
		var clock = new ClockPeripheral (cpu, 16_000_000, ClockPeripheral.ClockConfig);
		_ = new WatchdogPeripheral (cpu, WatchdogPeripheral.WatchdogConfig, clock);
		var spm = new SelfProgrammingPeripheral (cpu, SelfProgrammingPeripheral.Atmega328PConfig);
		_usart.OnByteTransmit = _received.Add;

		// Parse into a copy of flash, so whatever is already there stays
		var image = cpu.ProgBytes.ToArray ();
		Assert.That (IntelHex.Parse (OptibootHex, image).Errors, Is.Empty);
		cpu.LoadProgram (image);
		// The Uno's high fuse: 256-word boot section, BOOTRST programmed
		spm.HighFuse = 0xde;
		// Optiboot only stays when the reset was external (EXTRF), as after the Uno's DTR pulse
		cpu.Reset ();
		Assert.That (cpu.Pc, Is.EqualTo (0x3f00u));
		// Three LED flashes of 1/16 s each, then it listens
		_runner.Run (7_000_000);

		var sketch = new byte[2 * PageBytes];
		Array.Fill (sketch, (byte)0xff);
		Assert.That (IntelHex.Parse (BlinkHex, sketch).Errors, Is.Empty);

		Assert.That (Transact (2, 0x30, CrcEop), Is.EqualTo (new byte[] { StkInSync, StkOk }), "STK_GET_SYNC");
		Assert.That (Transact (3, 0x41, 0x81, CrcEop), Is.EqualTo (new byte[] { StkInSync, 4, StkOk }), "STK_GET_PARAMETER major version");
		Assert.That (Transact (2, [0x42, .. new byte[20], CrcEop]), Is.EqualTo (new byte[] { StkInSync, StkOk }), "STK_SET_DEVICE");
		Assert.That (Transact (2, 0x50, CrcEop), Is.EqualTo (new byte[] { StkInSync, StkOk }), "STK_ENTER_PROGMODE");
		Assert.That (Transact (5, 0x75, CrcEop), Is.EqualTo (new byte[] { StkInSync, 0x1e, 0x95, 0x0f, StkOk }), "STK_READ_SIGN");

		for (var page = 0; page < sketch.Length / PageBytes; page++) {
			var word = page * PageBytes / 2;
			Assert.That (Transact (2, 0x55, (byte)word, (byte)(word >> 8), CrcEop), Is.EqualTo (new byte[] { StkInSync, StkOk }), "STK_LOAD_ADDRESS");
			byte[] program = [0x64, 0x00, PageBytes, (byte)'F', .. sketch.AsSpan (page * PageBytes, PageBytes), CrcEop];
			Assert.That (Transact (2, program), Is.EqualTo (new byte[] { StkInSync, StkOk }), $"STK_PROG_PAGE {page}");
		}
		for (var page = 0; page < sketch.Length / PageBytes; page++) {
			var word = page * PageBytes / 2;
			Transact (2, 0x55, (byte)word, (byte)(word >> 8), CrcEop);
			var reply = Transact (PageBytes + 2, 0x74, 0x00, PageBytes, (byte)'F', CrcEop);
			Assert.That (reply, Is.EqualTo ((byte[])[StkInSync, .. sketch.AsSpan (page * PageBytes, PageBytes), StkOk]), $"STK_READ_PAGE {page}");
		}

		var resets = 0;
		cpu.OnPeripheralReset += () => resets++;
		Assert.That (Transact (2, 0x51, CrcEop), Is.EqualTo (new byte[] { StkInSync, StkOk }), "STK_LEAVE_PROGMODE");

		Assert.That (cpu.ProgBytes[..sketch.Length].ToArray (), Is.EqualTo (sketch), "flash holds the sketch");
		Assert.That (cpu.ProgBytes[0x7e00..0x7ff2].ToArray (), Is.EqualTo (image[0x7e00..0x7ff2]), "Optiboot is intact");

		// The 16 ms watchdog resets the chip; without EXTRF Optiboot jumps to the sketch at 0. Low fuse 0xFF holds the
		// reset for "16K CK" and "14CK + 65ms" (Table 9-4): 1,040,398 cycles, after which the reset sequence runs again
		_runner.Run (16_000_000 / 1000 * 20 + 1_040_398);
		Assert.That (resets, Is.EqualTo (2), "one watchdog reset, and its release");
		var toggles = 0;
		portB.AddListener ((value, oldValue) => { if (((value ^ oldValue) & 0x20) != 0) toggles++; });
		_runner.Run (16_000_000 / 1000 * 10);

		Assert.Multiple (() => {
			Assert.That (toggles, Is.InRange (9, 11), "PB5 toggles every millisecond for 10 ms");
			Assert.That (cpu.Pc, Is.LessThan (0x3f00u), "the sketch runs, not the bootloader");
		});
	}
}
