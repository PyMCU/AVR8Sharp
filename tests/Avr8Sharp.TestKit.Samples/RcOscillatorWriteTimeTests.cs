using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// The EEPROM and flash write times of the ATtinies follow their calibrated RC oscillator: "Note that this oscillator is
/// used to time EEPROM and Flash write accesses, and these write times will be affected accordingly" (ATtiny25/45/85
/// 6.5.1, ATtiny24/44/84 6.5.1, OSCCAL), "The calibrated Oscillator is used to time EEPROM and Flash access" (ATtiny13A
/// 6.4.1). With the chip on that oscillator a write lasts a fixed number of CPU cycles whatever OSCCAL says; on an
/// external clock it lasts the nominal time at the frequency OSCCAL gives the oscillator.
/// </summary>
[TestFixture]
public class RcOscillatorWriteTimeTests
{
    // 3.4 ms (Table 5-1, erase and write) and 4.1 ms (the SPM time the emulator takes for a page operation) at the nominal frequency
    private const double EepromSeconds = 0.0034;
    private const double SpmSeconds = 0.0041;

    public static IEnumerable<TestCaseData> Chips()
    {
        // OSCCAL moved well off the calibration byte (0x80 on the 85 and 84, 0x58 on the 13A)
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny85Simulation()), 8_000_000.0, (byte)0x50, (byte)0xe0).SetName("ATtiny85");
        yield return new TestCaseData(new Func<AvrTestSimulation>(ATtinyX4Simulation.ATtiny84), 8_000_000.0, (byte)0x50, (byte)0xe0).SetName("ATtiny84");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ATtiny13Simulation()), 9_600_000.0, (byte)0x30, (byte)0x78).SetName("ATtiny13A");
    }

    // OSCCAL, then an atomic EEPROM write; the loop waits
    private static string EepromWrite(byte osccal) => $@"
        LDI r16, {osccal}
        OUT 0x31, r16
        LDI r16, 0
        OUT 0x1e, r16
        OUT 0x1d, r16
        SBI 0x1c, 2
        SBI 0x1c, 1
loop:   RJMP loop
";

    // OSCCAL, then a page erase of the page at byte 0x100
    private static string PageErase(byte osccal) => $@"
        LDI r16, {osccal}
        OUT 0x31, r16
        LDI r30, 0x00
        LDI r31, 0x01
        LDI r16, 0x03
        OUT 0x37, r16
        SPM
loop:   RJMP loop
";

    private static long Measure(AvrTestSimulation sim, string asm, ushort register, byte bit)
    {
        sim.WithAsm(asm);
        sim.RunUntil(s => (s.Data[register] & bit) != 0, 100);
        var started = sim.Cpu.Cycles;
        sim.RunUntil(s => (s.Data[register] & bit) == 0, 200_000);
        return (long)(sim.Cpu.Cycles - started);
    }

    private static void EnableSelfProgramming(AvrTestSimulation sim)
    {
        switch (sim)
        {
            case ATtiny85Simulation t: t.SelfProgramming.ExtendedFuse = 0xfe; break;
            case ATtinyX4Simulation t: t.SelfProgramming.ExtendedFuse = 0xfe; break;
            case ATtiny13Simulation t: t.SelfProgramming.HighFuse = 0xef; break;
        }
    }

    private static void SetLowFuse(AvrTestSimulation sim, byte low)
    {
        switch (sim)
        {
            case ATtiny85Simulation t: t.SelfProgramming.LowFuse = low; break;
            case ATtinyX4Simulation t: t.SelfProgramming.LowFuse = low; break;
            case ATtiny13Simulation t: t.SelfProgramming.LowFuse = low; break;
        }
    }

    [TestCaseSource(nameof(Chips))]
    [Description("On the RC oscillator the EEPROM write takes 3.4 ms of the nominal frequency in CPU cycles whatever OSCCAL says")]
    public void EepromWriteOnTheRcOscillator(Func<AvrTestSimulation> create, double nominal, byte osccal, byte externalClock)
    {
        var sim = create();
        var cycles = Measure(sim, EepromWrite(osccal), 0x3c, 0x02);
        Assert.That(cycles, Is.EqualTo(EepromSeconds * nominal).Within(20));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("On the RC oscillator a page erase takes the SPM time of the nominal frequency in CPU cycles whatever OSCCAL says")]
    public void PageEraseOnTheRcOscillator(Func<AvrTestSimulation> create, double nominal, byte osccal, byte externalClock)
    {
        var sim = create();
        EnableSelfProgramming(sim);
        var cycles = Measure(sim, PageErase(osccal), 0x57, 0x01);
        Assert.That(cycles, Is.EqualTo(SpmSeconds * nominal).Within(20));
    }

    [TestCaseSource(nameof(Chips))]
    [Description("On an external clock the RC oscillator still times the writes: OSCCAL stretches or shortens them in CPU cycles")]
    public void WritesOnAnExternalClockFollowOsccal(Func<AvrTestSimulation> create, double nominal, byte osccal, byte externalClock)
    {
        var sim = create();
        SetLowFuse(sim, externalClock);
        EnableSelfProgramming(sim);
        var factor = sim.Clock!.RcOscillatorFactor;
        var frequency = sim.Clock.Frequency;
        var eeprom = Measure(sim, EepromWrite(osccal), 0x3c, 0x02);
        var factorAtWrite = sim.Clock.RcOscillatorFactor;

        var spmSim = create();
        SetLowFuse(spmSim, externalClock);
        EnableSelfProgramming(spmSim);
        var spm = Measure(spmSim, PageErase(osccal), 0x57, 0x01);
        Assert.Multiple(() =>
        {
            Assert.That(factor, Is.EqualTo(1), "at the calibration byte the oscillator is on its nominal frequency");
            Assert.That(factorAtWrite, Is.LessThan(0.95), "the OSCCAL written slows the oscillator");
            Assert.That(sim.Clock.Frequency, Is.EqualTo(frequency), "the CPU clock does not follow OSCCAL");
            Assert.That(eeprom, Is.EqualTo(EepromSeconds * frequency / factorAtWrite).Within(20));
            Assert.That(spm, Is.EqualTo(SpmSeconds * frequency / factorAtWrite).Within(20));
        });
    }

    [Test(Description = "ATtiny85: the figure's points 64 -> 6.2 MHz, 96 -> 7.6 MHz and 128 -> 7.5 MHz put OSCCAL = 0x50 at " +
                        "7.6 x (6.2 / 7.6)^(1/2) = 6.864 MHz, 0.9152 of the calibration value: on an 8 MHz external clock the EEPROM " +
                        "write takes 27,200 / 0.9152 = 29,720 cycles")]
    public void Attiny85EepromWriteOnAnExternalClock()
    {
        var tiny = new ATtiny85Simulation();
        tiny.SelfProgramming.LowFuse = 0xe0;
        var cycles = Measure(tiny, EepromWrite(0x50), 0x3c, 0x02);
        Assert.That(cycles, Is.EqualTo(29_720).Within(30));
    }

    public static IEnumerable<TestCaseData> Megas()
    {
        // The typical curve at 25 °C: OSCCAL 0x00 against the calibration byte 0x80, 4.25 / 6.3 MHz on the ATmega328P
        // (Figure 31-370) and 4.3 / 7.2 MHz on the ATmega2560 (Figure 32-39)
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoUnoSimulation()), 4.25 / 6.3).SetName("ATmega328P");
        yield return new TestCaseData(new Func<AvrTestSimulation>(() => new ArduinoMegaSimulation()), 4.3 / 7.2).SetName("ATmega2560");
    }

    private static SelfProgrammingPeripheral SelfProgrammingOf(AvrTestSimulation sim) =>
        sim is ArduinoUnoSimulation uno ? uno.SelfProgramming : ((ArduinoMegaSimulation)sim).SelfProgramming;

    [TestCaseSource(nameof(Megas))]
    [Description("ATmega328P 8.4 and 9.12.1, ATmega2560 8.3.1 and 10.13.1: \"The calibrated Oscillator is used to time the EEPROM " +
                 "accesses\", \"Note that this oscillator is used to time EEPROM and Flash write accesses, and these write times will be " +
                 "affected accordingly\": on the presets' crystal, OSCCAL = 0x00 slows the oscillator and stretches the EEPROM write and the " +
                 "page erase by the curve's ratio, and leaves the CPU clock alone")]
    public void MegaWritesFollowOsccal(Func<AvrTestSimulation> create, double ratio)
    {
        var sim = create();
        var frequency = sim.Clock!.Frequency;
        var eeprom = Measure(sim, @"
        LDI r16, 0
        STS 0x66, r16
        OUT 0x21, r16
        OUT 0x20, r16
        SBI 0x1f, 2
        SBI 0x1f, 1
loop:   RJMP loop
", 0x3f, 0x02);

        var spmSim = create();
        var spm = SelfProgrammingOf(spmSim);
        spmSim.Cpu.WriteData(0x66, 0);
        // From the boot section: ldi r30, 0; ldi r31, 1; ldi r16, PGERS | SPMEN; out SPMCSR, r16; spm; rjmp .-2
        ushort[] erase = [0xE0E0, 0xE0F1, 0xE003, 0xBF07, 0x95E8, 0xCFFF];
        for (var i = 0; i < erase.Length; i++) spmSim.Cpu.ProgramMemory[spm.BootStart + i] = erase[i];
        spmSim.Cpu.Pc = spm.BootStart;
        spmSim.RunUntil(s => (s.Data[0x57] & 0x01) != 0, 100);
        var started = spmSim.Cpu.Cycles;
        spmSim.RunUntil(s => (s.Data[0x57] & 0x01) == 0, 200_000);
        var erased = (long)(spmSim.Cpu.Cycles - started);

        Assert.Multiple(() =>
        {
            Assert.That(sim.Clock.Frequency, Is.EqualTo(frequency), "the CPU clock stays on the crystal");
            Assert.That(sim.Clock.RcOscillatorFactor, Is.EqualTo(ratio).Within(0.001));
            Assert.That(eeprom, Is.EqualTo(EepromSeconds * frequency / ratio).Within(20), "the EEPROM write");
            Assert.That(erased, Is.EqualTo(SpmSeconds * frequency / ratio).Within(20), "the page erase");
        });
    }

    [TestCaseSource(nameof(Megas))]
    [Description("At the calibration byte the megas' writes take their nominal time: 3.4 ms of the 16 MHz crystal")]
    public void MegaWritesAtTheCalibrationByte(Func<AvrTestSimulation> create, double ratio)
    {
        var sim = create();
        var cycles = Measure(sim, @"
        LDI r16, 0
        OUT 0x21, r16
        OUT 0x20, r16
        SBI 0x1f, 2
        SBI 0x1f, 1
loop:   RJMP loop
", 0x3f, 0x02);
        Assert.That(cycles, Is.EqualTo(54_400).Within(20));
    }
}
