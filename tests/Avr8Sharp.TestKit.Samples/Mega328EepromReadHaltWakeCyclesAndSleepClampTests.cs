using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;
using AVR8Sharp.Core;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P (DS40002061B) chapters 8, 10 and 11, fourth audit pass, by firmware on the Uno preset: the cycle counts the earlier
/// tests gave only as a lower bound or as a difference, the input clamp of every sleep mode, and WDCE written again in its window.
/// </summary>
[TestFixture]
public class Mega328EepromReadHaltWakeCyclesAndSleepClampTests
{
    [Test(Description = "8.4.1 and 8.6.3 EERE: \"When the EEPROM is read, the CPU is halted for four cycles before the next instruction is " +
                        "executed\": SBI EECR,EERE takes its two cycles and exactly four more, and the data is there for the next IN")]
    public void EepromRead_HaltsTheCpuForExactlyFourCycles()
    {
        var uno = new ArduinoUnoSimulation();
        uno.Eeprom.Backend.WriteMemory(7, 0x3C);
        uno.WithAsm(@"
            ldi r16, 7
            out 0x21, r16       ; EEARL
            sbi 0x1F, 0         ; EERE
            in r20, 0x20        ; EEDR
            break");
        uno.RunInstructions(2);
        var before = uno.Cpu.Cycles;
        uno.RunInstructions(1);
        var afterSbi = uno.Cpu.Cycles;
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(afterSbi - before, Is.EqualTo(6), "SBI EERE and the halt");
            Assert.That(uno.Data[20], Is.EqualTo(0x3C), "data available at once");
        });
    }

    // Cycles from the INT0 low level to the dispatch of its vector, power-down, the calibrated RC oscillator (6 CK from power-down)
    [Test(Description = "10.1: \"If an enabled interrupt occurs while the MCU is in a sleep mode, the MCU wakes up. The MCU is then halted for " +
                        "four cycles in addition to the start-up time, executes the interrupt routine\"; Table 9-12: 6 CK from power-down " +
                        "with the calibrated RC oscillator; 12.4 (CPU core 7.7.1): the interrupt response takes four cycles before the " +
                        "vector. From the cycle the level is applied: one cycle in which it is seen, 6 CK, 4 of halt, 4 of response")]
    public void PowerDownWakeUp_IsTheStartUpTimeAndFourCyclesBeforeTheResponse()
    {
        var uno = new ArduinoUnoSimulation();
        uno.SelfProgramming.LowFuse = 0xE2;
        uno.WithAsm(@"
            rjmp main
.org 0x04
            reti
.org 0x100
main:       ldi r16, 1
            out 0x1d, r16       ; INT0, low level
            ldi r16, 0x05       ; power-down, SE
            out 0x33, r16
            sei
loop:       sleep
            rjmp loop");
        ulong dispatched = 0;
        // Raised as the response begins: the vector is reached four cycles later
        uno.Cpu.OnInterruptDispatch += (_, _) => { if (dispatched == 0) dispatched = uno.Cpu.Cycles + 4; };
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True);
        var low = uno.Cpu.Cycles;
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(1);
        Assert.That((long)(dispatched - low), Is.EqualTo(1 + 6 + 4 + 4));
    }

    [TestCase(0x01, true, TestName = "Idle: PD2's input stays on, the pulse sets PCIF2")]
    [TestCase(0x03, true, TestName = "ADC noise reduction: clkADC runs, the input stays on, the pulse sets PCIF2")]
    [TestCase(0x05, false, TestName = "Power-down: the input is clamped, no PCIF2")]
    [TestCase(0x07, false, TestName = "Power-save: the input is clamped, no PCIF2")]
    [TestCase(0x0D, false, TestName = "Standby: the input is clamped, no PCIF2")]
    [TestCase(0x0F, false, TestName = "Extended standby: the input is clamped, no PCIF2")]
    [Description("10.10.6: \"In sleep modes where both the I/O clock (clkI/O) and the ADC clock (clkADC) are stopped, the input buffers of " +
                 "the device will be disabled\"; Table 10-1: clkADC runs in idle and ADC noise reduction, neither runs in power-down, " +
                 "power-save, standby and extended standby. PD2 with PCINT18 in PCMSK2, PCIE2 and INT0 clear (no term of its DIEOE holds): " +
                 "a pulse during the sleep reaches the pin change logic only where the input is on")]
    public void PinChangeInputDuringSleep_FollowsTheClockDomains(int smcr, bool seen)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            ldi r16, 0x04
            sts 0x6D, r16       ; PCMSK2: PCINT18
            ldi r16, {smcr}
            out 0x33, r16
            sleep
            break");
        uno.RunMilliseconds(1);
        Assert.That(uno.Cpu.IsSleeping, Is.True, "asleep");
        uno.PortD.SetPinValue(2, true);
        uno.RunMilliseconds(1);
        uno.PortD.SetPinValue(2, false);
        uno.RunMilliseconds(1);
        Assert.That(uno.Data[0x3B] & 0x04, Is.EqualTo(seen ? 0x04 : 0), "PCIF2");
    }

    [Test(Description = "11.9.2 WDCE: \"Once written to one, hardware will clear WDCE after four clock cycles\": a second WDCE | WDE write " +
                        "two cycles into the window writes WDCE to one again, so it reads one through the fourth cycle after that write, " +
                        "and a prescaler write there is taken")]
    public void WdceWrittenAgainInTheWindow_ReadsOneFourCyclesAfterTheSecondWrite()
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm(@"
            ldi r16, 0x18       ; WDCE | WDE
            ldi r17, 0x0F       ; WDE, WDP2:0
            sts 0x60, r16
            sts 0x60, r16       ; two cycles later
            nop
            nop
            lds r20, 0x60       ; third and fourth cycle after the second write: read in the fourth
            ldi r16, 0x18
            sts 0x60, r16
            sts 0x60, r16
            nop
            nop
            sts 0x60, r17       ; fourth cycle after the second write
            lds r21, 0x60
            break");
        uno.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[20] & 0x10, Is.EqualTo(0x10), "WDCE in the fourth cycle after the second write (sixth after the first)");
            Assert.That(uno.Data[21] & 0x27, Is.EqualTo(0x07), "WDP taken in the fourth cycle after the second write");
        });
    }
}
