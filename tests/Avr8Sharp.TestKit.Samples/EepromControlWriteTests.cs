using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// EEPE reads one only while an EEPROM write is in progress. EECR, EEMPE: "If EEMPE is zero, setting EEPE will have no
/// effect"; EEPE: "The EEMPE bit must be written to one before a logical one is written to EEPE, otherwise no EEPROM
/// write takes place. When the write access time has elapsed, the EEPE bit is cleared by hardware" (ATmega328P 8.6.3,
/// ATmega2560 9.2.1.3, ATtiny24/44/84 5.5.4, the same in the ATtiny25/45/85 and ATtiny13A).
/// </summary>
[TestFixture]
public class EepromControlWriteTests
{
    [Test(Description = "ATtiny84 5.5.4: EERE and EEPE written together with no EEMPE before start no write, and EEPE is clear once the " +
                        "longest access time is over")]
    public void EepeWrittenWithEereDoesNotStick()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x03\nout 0x1C, r16\nnop\nnop\nnop\nnop\nnop\nin r17, 0x1C\nbreak");
        sim.RunToBreak();
        sim.RunMilliseconds(10);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.ReadData(17) & 0x02, Is.Zero, "EEPE right after");
            Assert.That(sim.Cpu.ReadData(0x3C) & 0x02, Is.Zero, "EEPE 10 ms later");
        });
    }

    public static IEnumerable<TestCaseData> Chips()
    {
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoUnoSimulation()), (ushort)0x3F).SetName("ATmega328P");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny84), (ushort)0x3C).SetName("ATtiny84");
    }

    [TestCaseSource(nameof(Chips))]
    [Description("Every value of the six EECR bits in one write, after no EEMPE, after EEMPE inside its window (four cycles on) and after " +
                 "EEMPE outside it (five cycles on): EEPE reads one right after the write only when the write programs the byte, and is " +
                 "clear once the longest access time is over")]
    public void EepeReadsOneOnlyWhileAWriteIsInProgress(Func<AvrTestSimulation> create, ushort eecr)
    {
        var broken = new List<string>();
        foreach (var prior in new[] { -1, 4, 5 })
            for (var value = 0; value < 0x40; value++)
            {
                var sim = create();
                var cpu = sim.Cpu;
                var eeprom = (EepromPeripheral)sim.GetType().GetProperty("Eeprom")!.GetValue(sim)!;
                eeprom.Backend.WriteMemory(0, 0xF0);
                cpu.WriteData((ushort)(eecr + 1), 0x55);      // EEDR; EEAR is 0
                if (prior >= 0)
                {
                    cpu.WriteData(eecr, 0x04);                // EEMPE
                    cpu.Cycles += (ulong)prior;
                    cpu.Tick();
                }
                cpu.WriteData(eecr, (byte)value);
                var eepe = (cpu.ReadData(eecr) & 0x02) != 0;
                for (var i = 0; i < 100; i++)
                {
                    cpu.Cycles += 2_000;
                    cpu.Tick();
                }
                var programmed = eeprom.Backend.ReadMemory(0) != 0xF0;
                var after = (cpu.ReadData(eecr) & 0x02) != 0;
                if (eepe != programmed || after)
                    broken.Add($"EEMPE {(prior < 0 ? "none" : $"+{prior}")}, EECR 0x{value:X2}: EEPE {eepe}, programmed {programmed}, EEPE after {after}");
            }
        Assert.That(broken, Is.Empty);
    }
}
