using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny13A (DS40002307A) 12.3 and ATtiny25/45/85 (2586Q) 11.3.3, the external clock: "The T0 pin is sampled once
/// every system clock cycle by the pin synchronization logic. The synchronized (sampled) signal is then passed through
/// the edge detector", Figure 12-2 / 11-3 placing both ahead of the clock select, and "Enabling and disabling of the
/// clock input must be done when T0 has been stable for at least one system clock cycle". With T0 stable when TCCR0B
/// selects it, an edge in the very next cycle is one the edge detector sees: it is counted, after the "2.5 to 3.5
/// system clock cycles" (three, the documented rounding).
/// </summary>
public abstract class ATtinyT0EdgeAfterTheClockSelect
{
    protected abstract AvrTestSimulation New();

    [Test(Description = "12.3 / 11.3.3: OUT TCCR0B = 7 with T0 low and stable, OUT PORTB2 = 1 in the next cycle: the edge " +
                        "counts: an IN two clocks after the pin changed reads 0, one three clocks after it reads 1")]
    public void EdgeInTheCycleAfterTheClockSelectIsCounted()
    {
        var s = New();
        s.WithAsm(@"
            ldi r16, 4
            out 0x17, r16   ; DDRB: PB2 (T0) an output, low
            ldi r17, 7
            nop
            nop
            out 0x33, r17   ; TCCR0B: T0, rising edge
            out 0x18, r16   ; PORTB2 high in the next cycle: on the pin from the clock edge that ends it
            nop
            nop
            in r20, 0x32    ; two clock edges after the edge on the pin
            in r21, 0x32    ; three
        l: rjmp l
        ");
        s.RunCycles(40);
        Assert.That((s.Cpu.Mmio.Data[20], s.Cpu.Mmio.Data[21]), Is.EqualTo((0, 1)));
    }
}

[TestFixture]
public class ATtiny13T0EdgeAfterTheClockSelectTests : ATtinyT0EdgeAfterTheClockSelect
{
    protected override AvrTestSimulation New() => new ATtiny13Simulation();
}

[TestFixture]
public class ATtiny85T0EdgeAfterTheClockSelectTests : ATtinyT0EdgeAfterTheClockSelect
{
    protected override AvrTestSimulation New() => new ATtiny85Simulation();
}
