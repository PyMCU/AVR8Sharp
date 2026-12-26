using AVR8Sharp.Core;
using AVR8Sharp.Core.Decoders;
using AvrCpu = AVR8Sharp.Core.Cpu;

namespace Avr8Sharp.Tests;

/// <summary>
/// ATmega328P datasheet (DS40002061B), chapter 7: what the Status Register, the Global Interrupt Enable bit and the
/// two types of interrupts of 7.7 do on interrupt entry and return.
/// </summary>
[TestFixture]
public class Mega328CpuCoreInterruptHandlingTests
{
    private const ushort Flags = 0x100, Enables = 0x101;
    private const ushort Nop = 0x0000, Reti = 0x9518, Sei = 0x9478, Clc = 0x9488;
    private static readonly InterruptConfig Vector6 = new(6, Enables, 1, Flags, 1);
    private static readonly InterruptConfig Vector4 = new(4, Enables, 2, Flags, 2);
    private static readonly InterruptConfig Vector8 = new(8, Enables, 4, Flags, 4);

    private AvrCpu _cpu = null!;
    private readonly SwitchDecoder _decoder = new();

    [SetUp]
    public void SetUp() => _cpu = new AvrCpu(new ushort[0x4000], 2048);

    private void SetSreg(byte value) => _cpu.PutSreg(value);

    private void Step() { _decoder.Decode(_cpu); _cpu.Tick(); }

    [Test(Description = "7.3 and 7.7: 'The Status Register is not automatically stored when entering an interrupt routine, nor restored when returning from an interrupt routine'; 7.3.1: 'The I-bit is cleared by hardware after an interrupt has occurred, and is set by the RETI instruction'; 7.5 Table 7-1: only the return address goes on the stack, SP decremented by 2")]
    public void EntryPushesOnlyThePc_AndReturnLeavesTheFlagsOfTheRoutine()
    {
        _cpu.Pc = 0x50;
        SetSreg(0xFF);
        _cpu.Mmio.Data[Enables] = 1;
        _cpu.Mmio.Data[0x8FC] = 0xA5;
        _cpu.SetInterruptFlag(Vector6);
        _cpu.Tick();
        Assert.Multiple(() =>
        {
            Assert.That(_cpu.Pc, Is.EqualTo(6));
            Assert.That(_cpu.Sp, Is.EqualTo(0x8FD));
            Assert.That(_cpu.Mmio.Data[0x8FF], Is.EqualTo(0x50), "PCL");
            Assert.That(_cpu.Mmio.Data[0x8FE], Is.EqualTo(0x00), "PCH");
            Assert.That(_cpu.Mmio.Data[0x8FC], Is.EqualTo(0xA5), "nothing else pushed");
            Assert.That(_cpu.Sreg, Is.EqualTo(0x7F), "only I cleared");
        });
        _cpu.ProgramMemory[6] = Clc;
        _cpu.ProgramMemory[7] = Reti;
        Step();
        Step();
        Assert.Multiple(() =>
        {
            Assert.That(_cpu.Pc, Is.EqualTo(0x50));
            Assert.That(_cpu.Sp, Is.EqualTo(0x8FF));
            Assert.That(_cpu.Sreg, Is.EqualTo(0xFE), "C as the routine left it, I set");
        });
    }

    [Test(Description = "7.3.1: 'If the Global Interrupt Enable Register is cleared, none of the interrupts are enabled independent of the individual interrupt enable settings'")]
    public void GlobalEnableClear_NoInterruptWhateverTheEnables()
    {
        _cpu.Mmio.Data[Enables] = 7;
        _cpu.SetInterruptFlag(Vector4);
        _cpu.SetInterruptFlag(Vector6);
        _cpu.SetInterruptFlag(Vector8);
        for (var i = 0; i < 20; i++) Step();
        Assert.Multiple(() =>
        {
            Assert.That(_cpu.Pc, Is.EqualTo(20));
            Assert.That(_cpu.Sp, Is.EqualTo(0x8FF));
            Assert.That(_cpu.Mmio.Data[Flags], Is.EqualTo(7), "the flags stay set");
        });
    }

    [Test(Description = "7.7: 'The user software can write logic one to the I-bit to enable nested interrupts. All enabled interrupts can then interrupt the current interrupt routine', a lower priority one included; the instruction after SEI runs first")]
    public void SeiInARoutine_NestsAnyEnabledInterrupt([Values(4, 8)] int nested)
    {
        var second = nested == 4 ? Vector4 : Vector8;
        _cpu.ProgramMemory[6] = Sei;
        _cpu.Pc = 0x50;
        SetSreg(0x80);
        _cpu.Mmio.Data[Enables] = 7;
        _cpu.SetInterruptFlag(Vector6);
        _cpu.Tick(); // into the routine at 6
        _cpu.SetInterruptFlag(second);
        Step(); // SEI, the next instruction is held
        Assert.That(_cpu.Pc, Is.EqualTo(7));
        Step(); // the NOP at 7, then the nested entry
        Assert.Multiple(() =>
        {
            Assert.That(_cpu.Pc, Is.EqualTo(nested));
            Assert.That(_cpu.Mmio.Data[0x8FD], Is.EqualTo(8), "return address into the routine");
            Assert.That(_cpu.Sp, Is.EqualTo(0x8FB));
        });
    }

    [Test(Description = "7.7: 'If an interrupt condition occurs while the corresponding interrupt enable bit is cleared, the Interrupt Flag will be set and remembered until the interrupt is enabled, or the flag is cleared by software'")]
    public void FlagWhileDisabled_IsRememberedUntilEnabled([Values] bool clearedBySoftware)
    {
        _cpu.Pc = 0x50;
        SetSreg(0x80);
        _cpu.SetInterruptFlag(Vector6);
        for (var i = 0; i < 5; i++) Step();
        Assert.That(_cpu.Pc, Is.EqualTo(0x55));
        Assert.That(_cpu.Mmio.Data[Flags] & 1, Is.EqualTo(1));
        if (clearedBySoftware) _cpu.ClearInterruptByFlag(Vector6, 1); // a one written to the flag
        _cpu.Mmio.Data[Enables] = 1;
        _cpu.UpdateInterruptEnable(Vector6, 1);
        Step();
        Assert.That(_cpu.Pc, Is.EqualTo(clearedBySoftware ? 0x56u : 6u));
        Assert.That(_cpu.Sp, Is.EqualTo(clearedBySoftware ? 0x8FF : 0x8FD), clearedBySoftware ? "cleared: never served" : "served once enabled");
    }

    [Test(Description = "7.7: 'The second type of interrupts will trigger as long as the interrupt condition is present ... If the interrupt condition disappears before the interrupt is enabled, the interrupt will not be triggered'")]
    public void ConditionInterrupt_TriggersWhilePresentAndNotAfterItGoes()
    {
        var condition = new InterruptConfig(6, Enables, 1, Flags, 1, constant: true);
        _cpu.ProgramMemory[6] = Reti;
        _cpu.Pc = 0x50;
        SetSreg(0x80);
        _cpu.Mmio.Data[Enables] = 1;
        _cpu.SetInterruptFlag(condition);
        _cpu.Tick();
        Assert.That(_cpu.Pc, Is.EqualTo(6));
        Step(); // RETI, one main-program instruction is held
        Step(); // the NOP at 0x50, then the condition is served again
        Assert.That(_cpu.Pc, Is.EqualTo(6), "still present: served again");

        _cpu.Reset();
        SetSreg(0x80);
        _cpu.SetInterruptFlag(condition); // enable clear
        _cpu.ClearInterrupt(condition); // the condition goes
        _cpu.Mmio.Data[Enables] = 1;
        _cpu.UpdateInterruptEnable(condition, 1);
        Step();
        Assert.That(_cpu.Pc, Is.EqualTo(1), "gone before it was enabled: never served");
    }
}

internal static class SregAccess
{
    // I and T live in the data space, the six arithmetic flags in _sregArith
    public static unsafe void PutSreg(this AvrCpu cpu, byte value)
    {
        cpu._data[95] = value;
        cpu._sregArith = (byte)(value & 0x3F);
    }
}
