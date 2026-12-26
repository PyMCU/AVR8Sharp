using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.Tests;

/// <summary>
/// The edges of the ATmega2560's rule for Timer/Counter2 on its crystal (20.8): "If Timer/Counter2 is used to wake the
/// device up from Power-save or ADC Noise Reduction mode, precautions must be taken if the user wants to re-enter one of
/// these modes: The interrupt logic needs one TOSC1 cycle to be reset. If the time between wake-up and re-entering sleep
/// mode is less than one TOSC1 cycle, the interrupt will not occur, and the device will fail to wake up."
/// </summary>
[TestFixture]
public class Mega2560Timer2SleepRule
{
	// The overflow every 125,000 cycles wakes the chip, which goes back to the sleep of SMCR at once
	private static string Firmware (int smcr) => $@"
        RJMP main
.org 0x3C               ; TIMER2 OVF of the ATmega2560 (word 0x1E)
        INC r21
        RETI
main:   LDI r16, 0x20   ; ASSR = AS2
        STS 0xb6, r16
        LDI r16, 0x01
        STS 0xb1, r16   ; TCCR2B: the crystal undivided
        STS 0x70, r16   ; TIMSK2 = TOIE2
wait:   LDS r17, 0xb6
        ANDI r17, 0x01  ; TCR2BUB
        BRNE wait
        LDI r16, {smcr}
        OUT 0x33, r16
        SEI
loop:   SLEEP
        RJMP loop
";

	private static AVR8Sharp.Core.Cpu Mega (int smcr)
	{
		var cpu = new AVR8Sharp.Core.Cpu (new Utils.AsmProgram (Firmware (smcr)).Compile ().Program, 8192);
		_ = new TimerPeripheral (cpu, TimerPeripheral.Mega2560Timer2Config);
		return cpu;
	}

	[Test (Description = "ATmega2560 20.8 names Power-save and ADC Noise Reduction: idle, re-entered at once after each wake-up, " +
	                     "still takes every overflow")]
	public void IdleReenteredAtOnceTakesEveryOverflow ()
	{
		var cpu = Mega (0x01);                    // SE, idle
		new AVR8Sharp.Core.Decoders.NativeLutDecoder ().RunUntil (cpu, 1_010_000);
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (8));
	}

	[Test (Description = "ATmega2560 20.8 in ADC Noise Reduction mode, the other mode it names: the first overflow wakes the device, " +
	                     "which then fails to wake up")]
	public void AdcNoiseReductionReenteredAtOnceFailsToWakeUp ()
	{
		var cpu = Mega (0x03);                    // SE, ADC noise reduction
		new AVR8Sharp.Core.Decoders.NativeLutDecoder ().RunUntil (cpu, 1_010_000);
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (1));
	}

	[Test (Description = "After the interrupt lost to a too-early sleep in power-save, a reset clears AS2 and the rule: the firmware " +
	                     "run again is woken by its first overflow")]
	public void AResetEndsTheLostInterrupt ()
	{
		var cpu = Mega (0x07);                    // SE, power-save
		var decoder = new AVR8Sharp.Core.Decoders.NativeLutDecoder ();
		decoder.RunUntil (cpu, 400_000);
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (1), "the overflow at 250,000 is lost");
		cpu.Reset ();
		var before = cpu.Mmio.Data[21];
		decoder.RunUntil (cpu, cpu.Cycles + 200_000);
		Assert.That (cpu.Mmio.Data[21], Is.EqualTo (before + 1));
	}
}
