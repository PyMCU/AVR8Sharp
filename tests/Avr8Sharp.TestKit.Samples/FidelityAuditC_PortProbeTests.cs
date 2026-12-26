using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

// Scratch probes of the I/O-port chapter (ATmega2560, Ch 13); behaviour the code does with no test pinning it
[TestFixture]
public class FidelityAuditC_PortProbeTests
{
    private static int[] RunRegs(ArduinoMegaSimulation mega, string asm)
    {
        mega.Cpu.Pc = 0;
        mega.WithAsm(asm + "\nBREAK");
        mega.RunToBreak();
        return [mega.Data[20], mega.Data[21], mega.Data[22]];
    }

    [Test(Description = "13.4.20-22: PORTG, DDRG and PING bits 7:6 are reserved and read 0")]
    public void PortGHighBitsReadZero()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortG.SetPinValue(7, true);
        var r = RunRegs(mega, "LDI r16,0xFF\nOUT 0x13,r16\nOUT 0x14,r16\nNOP\nIN r20,0x13\nIN r21,0x14\nIN r22,0x12");
        Assert.That(r, Is.EqualTo(new[] { 0x3F, 0x3F, 0x3F }));
    }

    [Test(Description = "13.2.2: writing a one to PINxn toggles PORTxn whatever DDRxn; SBI toggles one bit (port L, extended I/O by STS)")]
    public void PinWriteTogglesPort()
    {
        var mega = new ArduinoMegaSimulation();
        var r = RunRegs(mega, "LDI r16,0x0F\nSTS 0x10B,r16\nLDI r16,0x81\nSTS 0x109,r16\nLDS r20,0x10B\nLDI r16,0x01\nOUT 0x05,r16\nSBI 0x03,1\nIN r21,0x05");
        Assert.That(r[0], Is.EqualTo(0x8E));
        Assert.That(r[1], Is.EqualTo(0x03));
    }

    [Test(Description = "Table 13-19 / 13.3.6: with JTAG enabled the pull-ups of PF7, PF5 and PF4 are on, PF6 has none")]
    public void JtagPullUps()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.HighFuse = 0x98;
        mega.Reset();
        mega.RunCycles(10);
        Assert.That(mega.PortF.GetPinState(7), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortF.GetPinState(5), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortF.GetPinState(4), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortF.GetPinState(6), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "Table 13-8: SPI master forces MISO (PB3) to input, its pull-up still from PORTB3")]
    public void SpiMasterMisoInputWithPullUp()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0xFF\nOUT 0x04,r16\nLDI r16,0x08\nOUT 0x05,r16\nLDI r16,0x50\nOUT 0x2C,r16\nNOP");
        Assert.That(mega.PortB.GetPinState(3), Is.EqualTo(PinState.InputPullup));
    }

    [Test(Description = "Table 13-8: SPI slave forces MOSI, SCK and SS to inputs, their pull-ups still from PORTB")]
    public void SpiSlaveInputsWithPullUp()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0xFF\nOUT 0x04,r16\nLDI r16,0x07\nOUT 0x05,r16\nLDI r16,0x40\nOUT 0x2C,r16\nNOP");
        Assert.That(mega.PortB.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortB.GetPinState(1), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortB.GetPinState(2), Is.EqualTo(PinState.InputPullup));
    }

    [Test(Description = "Table 13-14: TWEN keeps the pull-ups of PD0 and PD1 under PORTD (PUOV = PORTDn & !PUD)")]
    public void TwiPullUps()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0x03\nOUT 0x0B,r16\nLDI r16,0x04\nSTS 0xBC,r16\nNOP");
        Assert.That(mega.PortD.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortD.GetPinState(1), Is.EqualTo(PinState.InputPullup));
    }

    [Test(Description = "Tables 13-14, 13-17, 13-26, 13-29: RXENn makes RXDn an input with the pull-up of PORT; TXENn makes TXDn an output")]
    public void UsartPins()
    {
        var mega = new ArduinoMegaSimulation();
        // USART3: UCSR3B at 0x131; DDRJ = 0xFF, PORTJ bit 0 = 1, then RXEN3|TXEN3
        RunRegs(mega, "LDI r16,0xFF\nSTS 0x104,r16\nLDI r16,0x01\nSTS 0x105,r16\nLDI r16,0x18\nSTS 0x131,r16\nNOP");
        Assert.That(mega.PortJ.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        // USART2: DDRH = 0, TXEN2 (UCSR2B 0xD1)
        RunRegs(mega, "LDI r16,0x08\nSTS 0xD1,r16\nNOP");
        Assert.That(mega.PortH.GetPinState(1), Is.EqualTo(PinState.High));
    }

    [Test(Description = "Table 13-29 / 13-28: PJ7 has no pin change interrupt; PCMSK1 bit 7 is PJ6 (PCINT15)")]
    public void Pj7HasNoPcint()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0xFF\nSTS 0x6C,r16");
        mega.Cpu.WriteData(0x3B, 0x07);
        mega.PortJ.SetPinValue(7, true);
        mega.RunCycles(4);
        Assert.That(mega.Data[0x3B] & 0x02, Is.Zero, "PJ7");
        mega.PortJ.SetPinValue(6, true);
        mega.RunCycles(4);
        Assert.That(mega.Data[0x3B] & 0x02, Is.EqualTo(0x02), "PJ6");
    }

    [Test(Description = "Table 13-23: SRE makes PG0 (WR), PG1 (RD) outputs high and PG2 (ALE) an output low, whatever DDRG")]
    public void SreTakesPortG()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0x80\nSTS 0x74,r16\nNOP");
        Assert.That(mega.PortG.GetPinState(0), Is.EqualTo(PinState.High));
        Assert.That(mega.PortG.GetPinState(1), Is.EqualTo(PinState.High));
        Assert.That(mega.PortG.GetPinState(2), Is.EqualTo(PinState.Low));
    }

    [Test(Description = "Tables 13-4, 13-10: SRE: AD7:0 inputs with the pull-up of PORTA between accesses; A15:8 outputs, XMM=2 releases PC7:6")]
    public void SrePortsAandC()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0x01\nOUT 0x02,r16\nLDI r16,0x02\nSTS 0x75,r16\nLDI r16,0x80\nSTS 0x74,r16\nNOP");
        Assert.That(mega.PortA.GetPinState(0), Is.EqualTo(PinState.InputPullup));
        Assert.That(mega.PortA.GetPinState(1), Is.EqualTo(PinState.Input));
        Assert.That(mega.PortC.GetPinState(5), Is.EqualTo(PinState.Low));
        Assert.That(mega.PortC.GetPinState(6), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "13.3.5 CLKO: the divided clock is output on PE7 during reset with CKOUT programmed")]
    public void ClkoDuringReset()
    {
        var mega = new ArduinoMegaSimulation();
        mega.SelfProgramming.LowFuse = 0xBF;
        mega.Reset();
        Assert.That(mega.PortE.GetPinState(7), Is.Not.EqualTo(PinState.Input));
    }

    [Test(Description = "Tables 13-35, 13-25: T5 on PL2 clocks Timer5; ICP4 on PL0 captures for Timer4; T4 on PH7")]
    public void TimerInputsOnPortsLAndH()
    {
        var mega = new ArduinoMegaSimulation();
        RunRegs(mega, "LDI r16,0x07\nSTS 0x121,r16\nSTS 0xA1,r16");
        // Timer4 now on T4 rising edge; set it to clk with ICES4 for the capture after the edges
        for (var i = 0; i < 3; i++) { mega.PortL.SetPinValue(2, true); mega.RunCycles(4); mega.PortL.SetPinValue(2, false); mega.RunCycles(4); }
        Assert.That(mega.Cpu.ReadData(0x124), Is.EqualTo(3), "TCNT5 counted T5 edges");
        for (var i = 0; i < 2; i++) { mega.PortH.SetPinValue(7, true); mega.RunCycles(4); mega.PortH.SetPinValue(7, false); mega.RunCycles(4); }
        Assert.That(mega.Cpu.ReadData(0xA4), Is.EqualTo(2), "TCNT4 counted T4 edges");
        mega.Cpu.WriteData(0xA1, 0x41);
        mega.PortL.SetPinValue(0, true);
        mega.RunCycles(8);
        Assert.That(mega.Cpu.ReadData(0x39) & 0x20, Is.EqualTo(0x20), "ICF4 from PL0");
    }

    [Test(Description = "Table 13-16: INT4 enabled keeps PE4's input in power-down (DIEOE = INT4 ENABLE): a low level wakes")]
    public void Int4LevelWakesFromPowerDown()
    {
        var mega = new ArduinoMegaSimulation();
        mega.PortE.SetPinValue(4, true);
        mega.WithAsm(@"
            jmp main
            .org 0x14
            clr r17
            out 0x1D, r17
            ldi r21, 0x5A
            reti
            .org 0x200
        main:
            ldi r16, 0x10
            out 0x1D, r16
            ldi r16, 0x05
            out 0x33, r16
            sei
            sleep
            break
        ");
        mega.RunCycles(200);
        Assert.That(mega.Cpu.IsSleeping, Is.True);
        mega.PortE.SetPinValue(4, false);
        mega.RunToBreak();
        Assert.That(mega.Data[21], Is.EqualTo(0x5A));
    }
}
