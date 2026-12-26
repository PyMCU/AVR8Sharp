using static Avr8Sharp.TestKit.Samples.Audit3M2560C_PortOverrideTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), Table 13-22 (page 87), PG4/TOSC1: DIEOE = AS2, DIEOV = EXCLK. With AS2 and EXCLK set the
/// digital input of PG4 is enabled (Figure 13-5: PINxn takes that input through the synchroniser), and ASSR's EXCLK
/// description says the same ("the external clock input buffer is enabled and an external clock can be input on
/// Timer Oscillator 1 (TOSC1) pin"). 13.3.7's "pin PG4 is disconnected from the port" words the crystal case ("In
/// this mode, a Crystal Oscillator is connected to this pin"); docs/compat/index.md: "A pin's override row is the
/// pad's logic, and it is followed where a register description words the common case".
/// </summary>
[TestFixture]
public class Audit4M2560C_PortG4Exclk_FindingTests
{
    [TestCase(1, Description = "Table 13-22 PG4: DIEOE = AS2, DIEOV = EXCLK: with AS2 and EXCLK the input is enabled and PING4 reads a high level on the pin")]
    [TestCase(0, Description = "Table 13-22 PG4: DIEOE = AS2, DIEOV = EXCLK: with AS2 and EXCLK PING4 reads a low level on the pin")]
    public void PortG4_As2AndExclk_ReadsTheExternalClockLevel(int level)
    {
        Check('G', 4, "0x33=00 0x34=00 0xB6=40 0xB6=60", level, "Input", level);
    }
}
