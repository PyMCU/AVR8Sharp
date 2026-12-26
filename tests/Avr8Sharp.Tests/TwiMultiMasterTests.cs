using AVR8Sharp.Core.Peripherals;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// Two TWI masters of different speeds on one bus (ATmega328P datasheet, Multi-master Bus Systems, Arbitration and
/// Synchronization): "The serial clocks from all masters will be wired-ANDed, yielding a combined clock with a high
/// period equal to the one from the Master with the shortest high period. The low period of the combined clock is
/// equal to the low period of the Master with the longest low period."
/// </summary>
[TestFixture]
public class TwiMultiMaster
{
    const int PINC = 0x26;
    const byte SDA = 4;
    const byte SCL = 5;
    const int TWBR = 0xb8;
    const int TWSR = 0xb9;
    const int TWDR = 0xbb;
    const int TWCR = 0xbc;
    const int TWEN = 0x04;
    const int TWSTA = 0x20;
    const int TWINT = 0x80;

    private sealed class Chip
    {
        public readonly AvrCpu Cpu = new (new ushort[0x100], 2048);
        public readonly GpioPort PortC;

        public Chip (int twbr)
        {
            PortC = new GpioPort (Cpu, GpioPort.PortCConfig);
            _ = new TwiPeripheral (Cpu, TwiPeripheral.TwiConfig, 16_000_000);
            Cpu.WriteData (TWBR, (byte)twbr);
            Cpu.WriteData (TWCR, TWEN);
        }

        public int Status => Cpu.Mmio.Data[TWSR] & 0xf8;
        public bool Twint => (Cpu.Mmio.Data[TWCR] & TWINT) != 0;
    }

    [Test (Description = "Two masters, SCL periods of 16 and 32 cycles, START at the same time and the same first bits: the combined SCL is high for the shorter high period (8) and low for the longer low period (16); the master sending the first one where the other sends a zero loses arbitration")]
    public void DifferentSpeeds_SynchroniseAndArbitrate ()
    {
        var fast = new Chip (0); // 16 cycles: low 8, high 8
        var slow = new Chip (4); // 16 + 2 * 4 = 24 cycles: low 12, high 12
        var bus = new TwiPins.Bus ();
        bus.Attach (fast.PortC, SDA, SCL);
        bus.Attach (slow.PortC, SDA, SCL);
        var scl = new List<(ulong Cycle, bool Level)> ();
        fast.PortC.AddPinInputListener (SCL, level => scl.Add ((fast.Cpu.Cycles, level)));

        // Both chips on the same cycle before either acts, so that what one does reaches the other on that cycle
        void Step ()
        {
            fast.Cpu.Cycles++;
            slow.Cpu.Cycles++;
            fast.Cpu.Tick ();
            slow.Cpu.Tick ();
        }
        void Until (Func<bool> condition)
        {
            for (var i = 0; i < 10_000 && !condition (); i++) Step ();
            Assert.That (condition (), Is.True, "condition not met in time");
        }

        fast.Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
        slow.Cpu.WriteData (TWCR, TWINT | TWSTA | TWEN);
        Until (() => fast.Twint && slow.Twint);
        Assert.That ((fast.Status, slow.Status), Is.EqualTo ((0x08, 0x08)), "both see their START");
        scl.Clear ();

        // The same first five bits, 1010 0; the slow master sends a one in bit 6 where the fast one sends a zero
        fast.Cpu.WriteData (TWDR, 0xA4);
        slow.Cpu.WriteData (TWDR, 0xA6);
        fast.Cpu.WriteData (TWCR, TWINT | TWEN);
        slow.Cpu.WriteData (TWCR, TWINT | TWEN);
        Until (() => slow.Twint);
        Assert.That (slow.Status, Is.EqualTo (0x38), "arbitration lost in SLA, not addressed");
        Assert.That (slow.Cpu.Mmio.Data[TWDR], Is.EqualTo (0xA4), "TWDR holds the winner's address, the last byte on the bus");
        // "As long as the TWINT Flag is set, the SCL line is held low" (Control Unit): the loser stretches the bus until
        // its firmware takes the interrupt, as the Wire library's ISR does at once
        fast.Cpu.Cycles++; slow.Cpu.Cycles++; fast.Cpu.Tick (); slow.Cpu.Tick ();
        slow.Cpu.WriteData (TWCR, TWINT | TWEN);
        Until (() => fast.Twint);
        Assert.That (fast.Status, Is.EqualTo (0x20), "the winner sends its address to the end: nobody answers");

        // Up to the rise of bit 6, where the slow master lets go, every high period is the shorter one and every low
        // period the longer one
        Assert.That (scl[0].Level, Is.True);
        var shared = scl.Take (13).ToList ();
        var high = new List<ulong> ();
        var low = new List<ulong> ();
        for (var i = 1; i < shared.Count; i++)
            (shared[i - 1].Level ? high : low).Add (shared[i].Cycle - shared[i - 1].Cycle);
        Assert.Multiple (() => {
            Assert.That ((high.Count, low.Count), Is.EqualTo ((6, 6)));
            Assert.That (high, Is.All.EqualTo (8));
            Assert.That (low, Is.All.EqualTo (12));
        });
        // After that the fast master runs alone at its own rate
        var alone = scl.Skip (12).ToList ();
        Assert.That (alone, Has.Count.EqualTo (6));
        for (var i = 1; i < alone.Count; i++) Assert.That (alone[i].Cycle - alone[i - 1].Cycle, Is.EqualTo (8));
        Assert.That ((fast.Cpu.Mmio.Data[PINC] & (1 << SCL)) == 0, Is.True, "the winner holds SCL low with TWINT set");
    }
}
