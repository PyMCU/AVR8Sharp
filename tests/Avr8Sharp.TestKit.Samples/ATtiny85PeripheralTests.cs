using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny85 peripheral wiring: EEPROM address registers, Timer1 and INT0.
/// </summary>
[TestFixture]
public class ATtiny85PeripheralTests
{
    private const int EECR = 0x3C;
    private const int EEDR = 0x3D;
    private const int TIFR = 0x58;
    private const int GIFR = 0x5A;
    private const int TCNT1 = 0x4F;

    [Test]
    public void Eeprom_WriteWithInterruptsEnabled_DoesNotReadR0AsAddressHigh()
    {
        // avr-libc's eeprom_write_byte saves SREG in r0 before the timed sequence. With
        // interrupts enabled r0 is 0x80, which must not leak into the EEPROM address.
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            sei
            in   r0, 0x3F        ; r0 = SREG = 0x80
            ldi  r16, 0x00
            out  0x1F, r16       ; EEARH
            ldi  r16, 0x05
            out  0x1E, r16       ; EEARL = 5
            ldi  r16, 0x42
            out  0x1D, r16       ; EEDR
            ldi  r16, 0x04
            out  0x1C, r16       ; EEMPE
            ldi  r16, 0x02
            out  0x1C, r16       ; EEPE
            done: rjmp done
        ");

        Assert.DoesNotThrow(() => tiny.RunInstructions(20));
        tiny.RunMilliseconds(10);

        tiny.Cpu.WriteData(EECR, 0x01); // EERE
        Assert.That(tiny.Data[EEDR], Is.EqualTo(0x42));
    }

    [Test]
    public void Eeprom_AddressAboveTheArray_WrapsInsteadOfThrowing()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi  r16, 0x82
            out  0x1F, r16       ; EEARH with unused high bits set
            ldi  r16, 0x05
            out  0x1E, r16
            ldi  r16, 0x01
            out  0x1C, r16       ; EERE
            break
        ");

        Assert.DoesNotThrow(() => tiny.RunToBreak());
    }

    [Test(Description = "\"Writing the TSM bit to one activates the Timer/Counter Synchronization Mode. In this mode, the value that is written to the PSR0 bit is kept ... This ensures that the Timer/Counter0 is halted\"")]
    public void Timer0_TsmWithPsr0_HoldsTheCounter_AndTimer1KeepsItsGtccrBits()
    {
        const int GTCCR = 0x4C, TCCR0B = 0x53, TCNT0 = 0x52;
        const int TSM = 0x80, PWM1B = 0x40, COM1B1 = 0x20, PSR0 = 0x01;
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm("loop: rjmp loop");
        tiny.Cpu.WriteData(GTCCR, TSM | PSR0 | PWM1B | COM1B1);
        tiny.Cpu.WriteData(TCCR0B, 0x02);   // clk/8

        tiny.RunCycles(400);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Cpu.ReadData(TCNT0), Is.Zero, "halted while TSM keeps the prescaler in reset");
            Assert.That(tiny.Cpu.ReadData(GTCCR), Is.EqualTo(TSM | PSR0 | PWM1B | COM1B1));
        });

        tiny.Cpu.WriteData(GTCCR, PWM1B | COM1B1);   // TSM cleared: PSR0 clears with it and the timer starts
        tiny.RunCycles(400);
        Assert.Multiple(() =>
        {
            Assert.That(tiny.Cpu.ReadData(TCNT0), Is.EqualTo(50));
            Assert.That(tiny.Cpu.ReadData(GTCCR), Is.EqualTo(PWM1B | COM1B1), "Timer/Counter1's bits are as written");
        });
    }

    [Test(Description = "Asleep in power-down, an edge on INT0 is not seen, but the pin change interrupt of the same pin (PB2) is: it is how these chips are woken by an edge")]
    public void PinChange_WakesFromPowerDown_WithInt0SetToAnEdge()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            rjmp main
        .org 0x04               ; PCINT0, vector 2
            inc  r21
            reti
        main:
            ldi  r16, 0x32
            out  0x35, r16      ; MCUCR: SE, power-down, INT0 on the falling edge
            ldi  r16, 0x04
            out  0x15, r16      ; PCMSK: PCINT2
            ldi  r16, 0x20
            out  0x3B, r16      ; GIMSK: PCIE
            sei
        loop:
            sleep
            rjmp loop
        ");
        tiny.PortB.SetPinValue(2, true);
        tiny.RunCycles(200);
        Assert.That(tiny.Cpu.IsSleeping, Is.True);

        tiny.PortB.SetPinValue(2, false);
        tiny.RunCycles(200);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[21], Is.EqualTo(1), "woken by the pin change");
            Assert.That(tiny.Data[0x5A] & 0x40, Is.Zero, "INTF0: the edge itself was not seen");
        });
    }

    // Three-wire mode clocked from USCK: the host shifts a byte in while the chip sleeps
    [TestCase(0x20, true, true, TestName = "The USI counter overflow wakes the chip from idle")]
    // ADC noise reduction "halts clkI/O" (7.1.2) and the USI's clock with it: "In all other sleep modes, the clock is already
    // stopped" with "The current state of the peripheral is frozen" (7.3): the edges are not counted at all
    [TestCase(0x28, false, false, TestName = "The USI counter overflow does not wake the chip from ADC noise reduction")]
    // Table 10-5, PB2: "DIEOE = PCINT2 • PCIE + ADC1D + USISIE": with USISIE clear the clock pin is clamped in power-down
    // (10.2.5), so the counter does not see the host's edges at all
    [TestCase(0x30, false, false, TestName = "The USI counter overflow does not wake the chip from power-down")]
    public void Usi_OverflowWakesFromIdleOnly(int mcucr, bool wakes, bool counted)
    {
        const int USISR = 0x2E, USIOIF = 0x40, R21 = 21;
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm($@"
            rjmp main
        .org 0x1C               ; USI overflow, vector 14
            rjmp isr
        isr:
            inc  r21
            ldi  r17, 0x40
            out  0x0E, r17      ; USISR: write a one to USIOIF
            reti
        main:
            ldi  r16, {mcucr}
            out  0x35, r16      ; MCUCR: SE and the mode
            ldi  r16, 0x58
            out  0x0D, r16      ; USICR: USIOIE, three-wire, external clock
            sei
        loop:
            sleep
            rjmp loop
        ");
        tiny.RunCycles(200);
        Assert.That(tiny.Cpu.IsSleeping, Is.True);

        for (var edge = 0; edge < 16; edge++)
        {
            tiny.PortB.SetPinValue(2, edge % 2 == 0);
            tiny.RunCycles(50);
        }
        tiny.RunCycles(200);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[R21], Is.EqualTo(wakes ? 1 : 0));
            Assert.That(tiny.Data[USISR] & USIOIF, Is.EqualTo(wakes || !counted ? 0 : USIOIF),
                wakes ? "served" : counted ? "set, and waiting for another wake-up" : "the USI's clock stopped (and USCK clamped in power-down): nothing counted");
        });
    }

    [Test]
    public void Timer1_TccrWrite_DoesNotFreezePb1High()
    {
        // TCCR1 used to be mapped as TCCRB with TCCRA at address 0, so r0 was read as COM1A.
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi  r16, 0xFF
            mov  r0, r16
            ldi  r16, 0x02
            out  0x17, r16       ; DDRB: PB1 output
            ldi  r16, 0x01
            out  0x30, r16       ; TCCR1 = CS10
            done: rjmp done
        ");

        tiny.RunInstructions(20);
        tiny.RunMicroseconds(100);

        tiny.PortB.Should().HavePinLow(1);
        Assert.That(tiny.Cpu.ReadData(TCNT1), Is.Not.Zero);
    }

    [Test]
    public void Timer1_PwmMode_SetsTov1AtOcr1cAndNotTheTimer0Bit()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi  r16, 99
            out  0x2D, r16       ; OCR1C = 99
            ldi  r16, 0x41
            out  0x30, r16       ; TCCR1 = PWM1A | CS10
            done: rjmp done
        ");

        tiny.RunInstructions(20);
        tiny.RunCycles(150);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[TIFR] & 0x04, Is.EqualTo(0x04), "TOV1");
            Assert.That(tiny.Data[TIFR] & 0x10, Is.Zero, "OCF0A must stay clear");
        });
    }

    [Test]
    public void Timer1_Prescaler16384_IsSupported()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi  r16, 0x0F
            out  0x30, r16       ; CS1 = 15 -> /16384
            done: rjmp done
        ");

        tiny.RunInstructions(20);
        tiny.RunCycles(16384 * 3 + 16);

        Assert.That(tiny.Cpu.ReadData(TCNT1), Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Int0_FallingEdgeOnPb2_SetsIntf0()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm(@"
            ldi  r16, 0x40
            out  0x3B, r16       ; GIMSK: INT0
            ldi  r16, 0x02
            out  0x35, r16       ; MCUCR: ISC01 = falling edge
            break
        ");

        tiny.RunToBreak();
        // A level held at least a cycle: "pulses that last longer than one clock period will generate an interrupt"
        tiny.PortB.SetPinValue(2, true);
        tiny.RunCycles(2);
        Assert.That(tiny.Data[GIFR] & 0x40, Is.Zero);
        tiny.PortB.SetPinValue(2, false);
        // "The value on the INT0 pin is sampled before detecting edges": the edge is seen from the cycle PINB shows it
        tiny.RunCycles(2);

        Assert.That(tiny.Data[GIFR] & 0x40, Is.EqualTo(0x40));
    }
}
