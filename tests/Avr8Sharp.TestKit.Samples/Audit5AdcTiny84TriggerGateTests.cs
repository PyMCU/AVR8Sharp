using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth datasheet audit, ATtiny24/44/84 Figure 16-2 (ADC Auto Trigger Logic): the edge detector sits between the
/// source multiplexer and the ADATE gate, so setting ADATE while the selected flag is already set is no positive edge.
/// </summary>
[TestFixture]
public class Audit5AdcTiny84TriggerGateTests
{
    [Test(Description = "Figure 16-2: ADTS[2:0] selects the source, an EDGE DETECTOR follows, and only then the AND with ADATE; 16.4: \"When a positive edge occurs " +
                        "on the selected trigger signal, the ADC prescaler is reset and a conversion is started\"; \"the Interrupt Flag must be cleared in order to " +
                        "trigger a new conversion at the next interrupt event\"")]
    public void Adate_Set_Under_A_Set_Flag_Starts_Nothing([Values] bool sts)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        // ADTS = TOV0, ADEN at clk/4, Timer/Counter0 at clk/1: TOV0 is set by cycle 300. ADATE written about cycle 400, ADSC read just after
        // and about 300 cycles later, after the next overflow has come with TOV0 still set
        sim.WithAsm($@"
            ldi  r16, 0x04
            out  0x03, r16
            ldi  r16, 0x82
            out  0x06, r16
            ldi  r16, 0x01
            out  0x33, r16
            ldi  r17, 0xA2
            {string.Concat(Enumerable.Repeat("nop\n", sts ? 391 : 392))}
            {(sts ? "sts 0x26, r17" : "out 0x06, r17")}
            nop
            in   r24, 0x06
            in   r25, 0x38
            {string.Concat(Enumerable.Repeat("nop\n", 296))}
            in   r26, 0x06
        hang:
            rjmp hang
        ");
        sim.RunCycles(720);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[25] & 0x01, Is.EqualTo(0x01), "TOV0 set when ADATE was written");
            Assert.That(sim.Data[24] & 0xE0, Is.EqualTo(0xA0), "ADEN and ADATE, ADSC clear");
            Assert.That(sim.Data[26] & 0x50, Is.Zero, "no conversion later either");
        });
    }
}
