using static Avr8Sharp.TestKit.Samples.Audit5M2560W_WakeUpCycleTests;
using static Avr8Sharp.TestKit.Samples.Audit5M2560W2_OtherIoWakeUpTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 on the Mega preset: the cases of <see cref="Audit5M2560W_WakeUpCycleTests"/> where Table 11-1 excludes the
/// source, again with a check that sees a wake that ends in the same SLEEP. AssertNoWake there looks at the state at the
/// end only: a wake whose vector's BREAK runs as a NOP under RunCycles falls through to the reset vector and the firmware
/// sleeps again on the same SLEEP, which it cannot tell from a part that never woke.
/// </summary>
[TestFixture]
public class Audit5M2560W2_ExcludedModesStrictTests
{
    static readonly Mode[] Deep = { Mode.PowerDown, Mode.PowerSave, Mode.Standby, Mode.ExtendedStandby };

    public static IEnumerable<TestCaseData> PinCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Pins.Length; i++)
                if (!PinWakes(i, mode))
                    yield return new TestCaseData(mode, i).SetName($"{mode}: {Pins[i].Name} does not wake");
    }

    [TestCaseSource(nameof(PinCases))]
    [Description("Table 11-1 note 3: \"For INT7:4, only level interrupt\" outside idle; 15: the INT7:4 edges need the I/O clock")]
    public void PinEdgeOfAnExcludedMode(Mode mode, int pinIndex)
    {
        var p = Pins[pinIndex];
        var mega = Mega(p.Vector, p.Setup, mode);
        RunToSleep(mega);
        p.Port(mega).SetPinValue(p.Pin, false, mega.Cpu.Cycles + 7);
        StrictNoWake(mega, 100_000);
    }

    public static IEnumerable<TestCaseData> InternalCases()
    {
        foreach (Mode mode in Enum.GetValues(typeof(Mode)))
            for (var i = 0; i < Internal.Length; i++)
                if (!Internal[i].Wakes.Contains(mode))
                    yield return new TestCaseData(mode, i).SetName($"{mode}: {Internal[i].Name} does not wake");
    }

    [TestCaseSource(nameof(InternalCases))]
    [Description("Table 11-1, the columns Timer2 (synchronous: not ADCNRM, power-down, standby; asynchronous: not power-down, standby), " +
                 "ADC (idle and ADCNRM only) and Other I/O (idle only)")]
    public void InternalSourceOfAnExcludedMode(Mode mode, int sourceIndex)
    {
        var s = Internal[sourceIndex];
        var mega = Mega(s.Vector, s.Setup, mode);
        RunToSleep(mega);
        StrictNoWake(mega, 600_000);
    }

    [TestCaseSource(nameof(Deep))]
    [Description("Table 11-1, the column SPM/EEPROM Ready: X in idle and ADCNRM only. An EEPROM write in progress at the SLEEP with " +
                 "EERIE set; EEPE clears in the sleep and the part sleeps on")]
    public void EepromReadyOfAnExcludedMode(Mode mode)
    {
        var mega = Mega(0x3C, "ldi r16,0x00\n out 0x21,r16\n out 0x22,r16\n out 0x20,r16\n sbi 0x1F,2\n sbi 0x1F,1\n sbi 0x1F,3", mode);
        RunToSleep(mega);
        Assert.That(mega.Cpu.ReadData(0x3F) & 0x02, Is.Not.Zero, "EEPE set: the write in progress");
        StrictNoWake(mega, 200_000);
        Assert.That(mega.Cpu.ReadData(0x3F) & 0x02, Is.Zero, "EEPE cleared during the sleep");
    }

    [TestCaseSource(nameof(Deep))]
    [Description("Table 11-1, the column SPM/EEPROM Ready: SPMIE set with SPMEN clear stands as a request at the SLEEP; the part sleeps on")]
    public void SpmReadyOfAnExcludedMode(Mode mode)
    {
        var mega = Mega(0x50, "ldi r16,0x80\n out 0x37,r16", mode);
        RunToSleep(mega);
        StrictNoWake(mega, 100_000);
    }

    [TestCase(Mode.Idle)]
    [TestCase(Mode.AdcNoiseReduction)]
    [TestCase(Mode.PowerDown)]
    [TestCase(Mode.PowerSave)]
    [TestCase(Mode.Standby)]
    [TestCase(Mode.ExtendedStandby)]
    [Description("Table 11-1, the column TWI Address Match; 24.5.4: \"The Address Match unit is able to compare addresses even when the AVR " +
                 "MCU is in sleep mode, enabling the MCU to wake up if addressed by a Master\": SLA+W to 0x43 while TWAR holds 0x42 wakes " +
                 "nothing, in every mode")]
    public void TwiOtherAddressOfEachMode(Mode mode)
    {
        var mega = Mega(0x4E, "ldi r16,0x84\n sts 0xBA,r16\n ldi r16,0x45\n sts 0xBC,r16", mode);
        mega.Twi.EventHandler = new AVR8Sharp.Core.Peripherals.NoopTwiEventHandler(mega.Twi);
        RunToSleep(mega);
        var t = mega.Cpu.Cycles + 40;
        void Edge(byte pin, bool level) { mega.PortD.SetPinValue(pin, level, t); t += 40; }
        Edge(1, false);
        Edge(0, false);
        for (var i = 7; i >= 0; i--)
        {
            Edge(1, (0x86 >> i & 1) != 0);
            Edge(0, true);
            Edge(0, false);
        }
        Edge(0, true);
        Edge(0, false);
        StrictNoWake(mega, 100_000);
    }
}
