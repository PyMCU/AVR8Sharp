using AVR8Sharp.Core.Decoders;
using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Sixth audit, code ledger of Usart.cs region B (TxFrameEnd to LoadShift): lines no earlier test pinned.
/// </summary>
[TestFixture]
public class UsartCodeLedgerB
{
	const int UCSR0A = 0xc0, UCSR0B = 0xc1, UCSR0C = 0xc2, UBRR0L = 0xc4, UDR0 = 0xc6, DDRD = 0x2a;
	const int UDRE = 0x20, TXEN = 0x08;
	const byte TXD = 1, XCK = 4;

	sealed class Bench
	{
		public readonly AvrCpu Cpu = new (new ushort[8192], 8192);
		public readonly GpioPort PortD;
		public readonly UsartPeripheral Usart;
		public readonly List<(byte Value, ulong Cycle)> Sent = new ();
		public readonly List<(ulong Cycle, bool Level)> Txd = new ();
		readonly NativeLutDecoder _decoder = new ();

		public Bench ()
		{
			PortD = new GpioPort (Cpu, GpioPort.PortDConfig);
			Usart = new UsartPeripheral (Cpu, UsartPeripheral.Usart0Config, 16_000_000);
			Usart.OnByteTransmit = v => Sent.Add ((v, Cpu.EventCycle));
			PortD.AddPinInputListener (TXD, l => Txd.Add ((Cpu.EventCycle, l)));
		}

		public void RunTo (ulong cycle)
		{
			_decoder.RunUntil (Cpu, cycle);
			Assert.That (Cpu.Cycles, Is.EqualTo (cycle));
		}
	}

	[Test (Description = "ATmega328P 20.6.5 Disabling the Transmitter: \"The disabling of the Transmitter (setting the TXEN to zero) will not become effective until ongoing and pending transmissions are completed, i.e., when the Transmit Shift Register and Transmit Buffer Register do not contain data to be transmitted.\" A byte written to UDR0 after TXEN was cleared, while a frame is still being shifted out, is pending and goes out right after it (TxFrameEnd); only then is TXD let go")]
	public void Asynchronous_ByteWrittenAfterTxenClearedMidFrame_GoesOut ()
	{
		var b = new Bench ();
		b.Cpu.WriteData (UBRR0L, 0); // a tick every cycle from 0; txclk every 16, 160 cycles a frame
		b.Cpu.WriteData (UCSR0B, TXEN);
		b.Cpu.WriteData (UDR0, 0x41);
		b.RunTo (50);
		b.Cpu.WriteData (UCSR0B, 0);
		b.RunTo (60);
		Assert.That (b.Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo (UDRE), "precondition: the buffer is empty again");
		b.Cpu.WriteData (UDR0, 0x42);
		b.RunTo (600);
		Assert.Multiple (() => {
			Assert.That (b.Sent, Is.EqualTo (new[] { ((byte)0x41, 16UL), ((byte)0x42, 176UL) }));
			Assert.That (b.Txd.Where (t => t.Cycle >= 176).First (), Is.EqualTo ((176UL, false)), "the second start bit right after the first stop bit");
			Assert.That (b.PortD.GetPinState (TXD), Is.EqualTo (PinState.Input), "TXD let go once both frames are out");
		});
		b.Cpu.WriteData (UDR0, 0x43);
		b.RunTo (1000);
		Assert.That (b.Sent, Has.Count.EqualTo (2), "now disabled: a byte waits for TXEN");
	}

	[Test (Description = "ATmega328P 20.6.5 Disabling the Transmitter, synchronous master: the same rule on the free-running XCK path (ShiftEdge: TxFrameEnd at the end of a frame, the idle-transmitter branch with TXEN or _txCommitted)")]
	public void SynchronousMaster_ByteWrittenAfterTxenClearedMidFrame_GoesOut ()
	{
		var b = new Bench ();
		b.Cpu.WriteData (DDRD, 1 << XCK);
		b.Cpu.WriteData (UBRR0L, 3); // XCK half period 4, a bit 8 cycles, a frame 80
		b.Cpu.WriteData (UCSR0C, 0x46);
		b.Cpu.WriteData (UCSR0B, TXEN);
		b.Cpu.WriteData (UDR0, 0x41);
		b.RunTo (30);
		Assert.That (b.Sent, Has.Count.EqualTo (1), "precondition: the first frame is under way");
		b.Cpu.WriteData (UCSR0B, 0);
		b.RunTo (40);
		Assert.That (b.Cpu.Mmio.Data[UCSR0A] & UDRE, Is.EqualTo (UDRE), "precondition: the buffer is empty again");
		b.Cpu.WriteData (UDR0, 0x42);
		b.RunTo (400);
		Assert.That (b.Sent.Select (s => s.Value), Is.EqualTo (new byte[] { 0x41, 0x42 }));
		Assert.That (b.Sent[1].Cycle - b.Sent[0].Cycle, Is.EqualTo (80UL), "frame after frame");
		b.Cpu.WriteData (UDR0, 0x43);
		b.RunTo (800);
		Assert.That (b.Sent, Has.Count.EqualTo (2), "now disabled: a byte waits for TXEN");
	}
}
