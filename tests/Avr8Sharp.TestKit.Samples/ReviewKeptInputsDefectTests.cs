using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Review of 5570e42 and 496daed (KeptInputs, DisabledInputs, the USICR hook of the port). ATtiny25/45/85 Table 10-5,
/// PB2: "DIEOE = PCINT2 • PCIE + ADC1D + USISIE"; DIDR0: "The corresponding PIN Register bit will always read as zero
/// when this bit is set". Registers by data address: PINB 0x36, DIDR0 0x34, PCMSK 0x35, GIMSK 0x5B, USICR 0x2D, PRR 0x40.
/// </summary>
[TestFixture]
public class ReviewKeptInputsDefectTests
{
    static ATtiny85Simulation Idle()
    {
        var tiny = new ATtiny85Simulation();
        tiny.WithAsm("loop: rjmp loop");
        tiny.PortB.SetPinValue(2, true);
        tiny.RunCycles(10);
        return tiny;
    }

    static int Pb2(ATtiny85Simulation tiny)
    {
        tiny.RunCycles(4);
        return tiny.Cpu.Mmio.Data[0x36] & 0x04;
    }

    [Test(Description = "USISIE keeps PB2 against ADC1D also while the pin change interrupt is enabled on another pin")]
    public void UsisieKeepsThePinWhilePcieIsSetForAnotherPin()
    {
        var tiny = Idle();
        tiny.Cpu.WriteData(0x2D, 0x80);   // USISIE
        tiny.Cpu.WriteData(0x34, 0x04);   // ADC1D
        Assume.That(Pb2(tiny), Is.EqualTo(0x04), "USISIE alone keeps the input");
        tiny.Cpu.WriteData(0x35, 0x02);   // PCMSK = PCINT1 only
        tiny.Cpu.WriteData(0x5B, 0x20);   // PCIE
        Assert.That(Pb2(tiny), Is.EqualTo(0x04), "DIEOV = PCINT2 • PCIE + USISIE: USISIE still holds");
    }

    [Test(Description = "A USICR write refused under PRUSI does not set USISIE for the port either")]
    public void UsicrWriteRefusedUnderPrusiKeepsNothing()
    {
        var tiny = Idle();
        tiny.Cpu.WriteData(0x34, 0x04);   // ADC1D
        Assume.That(Pb2(tiny), Is.Zero);
        tiny.Cpu.WriteData(0x40, 0x02);   // PRUSI
        tiny.Cpu.WriteData(0x2D, 0x80);   // refused: USICR stays 0
        Assume.That(tiny.Cpu.Mmio.Data[0x2D], Is.Zero, "USICR took no write");
        Assert.That(Pb2(tiny), Is.Zero, "USISIE is clear: ADC1D disables the input");
    }

    [Test(Description = "A reset clears USICR, and with it the USISIE term the port keeps")]
    public void ResetForgetsUsisie()
    {
        var tiny = Idle();
        tiny.Cpu.WriteData(0x2D, 0x80);   // USISIE
        tiny.Reset();
        tiny.PortB.SetPinValue(2, true);
        tiny.RunCycles(10);
        Assume.That(tiny.Cpu.Mmio.Data[0x2D], Is.Zero, "USICR reset");
        tiny.Cpu.WriteData(0x34, 0x04);   // ADC1D
        Assert.That(Pb2(tiny), Is.Zero, "USISIE is clear after the reset: ADC1D disables the input");
    }
}
