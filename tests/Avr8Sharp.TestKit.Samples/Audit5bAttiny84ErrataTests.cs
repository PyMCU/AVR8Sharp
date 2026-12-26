using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 26, Errata: the two errata of the old revisions (ATtiny24 rev B and C, ATtiny44
/// rev A) are absent from the revisions in production ("No known errata": ATtiny24 rev D-E, ATtiny44 rev B-D, ATtiny84
/// rev A-B), which the preset models. Run by firmware, with the datasheet's own EEPROM_read example (5.3.6).
/// </summary>
[TestFixture]
public class Audit5bAttiny84ErrataTests
{
    static Func<ATtinyX4Simulation> Create(string chip) => chip switch
    {
        "ATtiny24" => ATtinyX4Simulation.ATtiny24,
        "ATtiny44" => ATtinyX4Simulation.ATtiny44,
        _ => ATtinyX4Simulation.ATtiny84,
    };

    // 5.3.6 EEPROM_read, address r18:r17, data into r16
    const string EepromRead = "EEPROM_read:\nsbic 0x1C, 1\nrjmp EEPROM_read\nout 0x1F, r18\nout 0x1E, r17\nsbi 0x1C, 0\nin r16, 0x1D\n";

    [TestCase("ATtiny24", 0x04, 500_000u)]
    [TestCase("ATtiny24", 0x08, 31_250u)]
    [TestCase("ATtiny44", 0x04, 500_000u)]
    [TestCase("ATtiny44", 0x08, 31_250u)]
    [TestCase("ATtiny84", 0x04, 500_000u)]
    [TestCase("ATtiny84", 0x08, 31_250u)]
    [Description("26.1.1 ATtiny24 rev D-E, 26.2.1 ATtiny44 rev B-D, 26.3.1 ATtiny84 rev A-B: \"No known errata\", so the erratum of ATtiny24 " +
                 "rev B/C and ATtiny44 rev A, \"Reading data from the EEPROM at system clock frequency below 900 kHz may result in wrong data " +
                 "read\", is gone: the firmware divides the 8 MHz clock by 16 or 256 (6.5.2, CLKPCE then CLKPS within four cycles) and the " +
                 "5.3.6 EEPROM_read example returns the stored byte")]
    public void EepromReadBelow900KilohertzReturnsTheByte(string chip, int clkps, uint frequency)
    {
        var sim = Create(chip)();
        sim.Eeprom.Backend.WriteMemory(0x45, 0xA5);
        sim.WithAsm("cli\nldi r20, 0x80\nldi r21, " + clkps + "\nout 0x26, r20\nout 0x26, r21\n" +
                    "ldi r18, 0\nldi r17, 0x45\nrcall EEPROM_read\nbreak\n" + EepromRead + "ret\n");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock.Frequency, Is.EqualTo(frequency), "precondition: the system clock is below 900 kHz");
            Assert.That(sim.Cpu.Mmio.Data[16], Is.EqualTo(0xA5));
        });
    }

    [TestCase("ATtiny24")]
    [TestCase("ATtiny44")]
    [TestCase("ATtiny84")]
    [Description("26.1.1 ATtiny24 rev D-E: \"No known errata\", so the erratum of ATtiny24 rev B, \"When the Memory Lock Bits LB2 and LB1 are " +
                 "programmed to mode 3, EEPROM read does not work from the application code\", is gone (19.1 Table 19-2: the lock modes " +
                 "restrict the programming interfaces): with LB2 = LB1 = 0, read by the firmware as 18.6.1 gives it, the 5.3.6 EEPROM_read " +
                 "example returns the stored byte")]
    public void EepromReadInLockMode3ReturnsTheByte(string chip)
    {
        var sim = Create(chip)();
        sim.SelfProgramming.LockBits = 0xFC;
        sim.Eeprom.Backend.WriteMemory(0x21, 0x3C);
        // 18.6.1: Z = 0x0001, RFLB and SPMEN, LPM within three cycles
        sim.WithAsm("ldi r30, 1\nldi r31, 0\nldi r20, 0x09\nout 0x37, r20\nlpm r19, Z\n" +
                    "ldi r18, 0\nldi r17, 0x21\nrcall EEPROM_read\nbreak\n" + EepromRead + "ret\n");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Mmio.Data[19] & 0x03, Is.Zero, "precondition: the firmware reads LB2 LB1 = 00, lock mode 3");
            Assert.That(sim.Cpu.Mmio.Data[16], Is.EqualTo(0x3C));
        });
    }
}
