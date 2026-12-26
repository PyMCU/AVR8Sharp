using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;
using static Avr8Sharp.TestKit.Samples.Audit3M2560C_PortOverrideTests;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), the rows of the override tables of chapter 13 whose value moves: PVOV and DDOV of the external
/// memory bus, the TWI, TXDn and MOSI, and DI, the digital input each alternate function takes from its pin.
/// </summary>
[TestFixture]
public class Audit3M2560C_PortOverrideSignalTests
{
    private static ArduinoMegaSimulation Run(string asm, ArduinoMegaSimulation? mega = null)
    {
        var m = mega ?? new ArduinoMegaSimulation();
        m.Cpu.Pc = 0;
        m.WithAsm(asm + "\nBREAK");
        m.RunToBreak();
        return m;
    }

    // ── Port A, Tables 13-4 and 13-5: DDOV = WR | ADA, PVOV = A • ADA | D OUTPUT • WR ─────────────────
    [Test(Description = "Tables 13-4/13-5: during a write AD7:0 are outputs carrying the address low byte (ADA), then the data (WR); between accesses inputs with PORTA's pull-ups")]
    public void PortA_WriteCarriesAddressThenData()
    {
        var m = new ArduinoMegaSimulation();
        var seen = new List<byte>();
        m.PortA.AddListener((value, _) => seen.Add(value));
        Run("LDI r16,0x80\nSTS 0x74,r16\nLDI r16,0x5A\nSTS 0x2234,r16\nNOP\nNOP", m);
        var address = seen.IndexOf(0x34);
        Assert.That(address, Is.GreaterThanOrEqualTo(0), string.Join(",", seen));
        Assert.That(seen.Skip(address).Contains((byte)0x5A), Is.True, string.Join(",", seen));
        Assert.That(m.PortA.GetPinState(1), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "Tables 13-4/13-5: during a read AD7:0 carry the address (ADA), then are inputs (DDOV = WR | ADA = 0) and the CPU takes DI = Dn INPUT")]
    public void PortA_ReadTakesTheData()
    {
        var m = new ArduinoMegaSimulation();
        var seen = new List<byte>();
        m.PortA.AddListener((value, _) => seen.Add(value));
        Run("LDI r16,0x80\nSTS 0x74,r16\nLDS r20,0x2234", m);
        Assert.That(seen, Does.Contain((byte)0x34));
        for (byte i = 0; i < 8; i++) m.PortA.SetPinValue(i, (0xA5 & 1 << i) != 0);
        Run("LDS r20,0x2234", m);
        Assert.That(m.Data[20], Is.EqualTo(0xA5));
    }

    [Test(Description = "Tables 13-10/13-11: PVOV = A15:8: after an access port C holds the address high byte, which PINC reads (DIEOE 0)")]
    public void PortC_CarriesTheHighAddress()
    {
        var m = Run("LDI r16,0x80\nSTS 0x74,r16\nLDS r20,0x8155\nNOP\nIN r21,0x06");
        Assert.That(m.PortC.GetPinState(7), Is.EqualTo(PinState.High));
        Assert.That(m.PortC.GetPinState(1), Is.EqualTo(PinState.Low));
        Assert.That(m.PortC.GetPinState(0), Is.EqualTo(PinState.High));
        Assert.That(m.Data[21], Is.EqualTo(0x81));
    }

    [Test(Description = "Table 13-23: PVOV = ALE, RD, WR on PG2:0: WR pulses low in a write, RD in a read, ALE high in both")]
    public void PortG_Strobes()
    {
        var m = new ArduinoMegaSimulation();
        var seen = new List<byte>();
        m.PortG.AddListener((value, _) => seen.Add(value));
        Run("LDI r16,0x80\nSTS 0x74,r16", m);
        seen.Clear();
        Run("STS 0x2234,r16", m);
        Assert.That(seen.Any(v => (v & 0x01) == 0), Is.True, "WR low");
        Assert.That(seen.Any(v => (v & 0x04) != 0), Is.True, "ALE high");
        Assert.That(seen.All(v => (v & 0x02) != 0), Is.True, "RD high");
        seen.Clear();
        Run("LDS r20,0x2234", m);
        Assert.That(seen.Any(v => (v & 0x02) == 0), Is.True, "RD low");
        Assert.That(seen.All(v => (v & 0x01) != 0), Is.True, "WR high");
    }

    // ── Table 13-14: PD1 and PD0 under TWEN, DDOV = SDA_OUT / SCL_OUT, PVOV = 0 ──────────────────────────
    [Test(Description = "Table 13-14: DDOV = SDA_OUT, SCL_OUT with PVOV 0: a START pulls SDA low, then SCL is held low while TWINT is set (open drain)")]
    public void Twi_StartPullsLow()
    {
        var m = new ArduinoMegaSimulation();
        // The preset answers the bus with a scripted slave: the master shows its side on the pins while the port is watched
        m.PortD.AddListener((_, _) => { });
        Write(m, "0x2B=03 0xB8=48 0xBC=A4");
        m.RunCycles(2000);
        Assert.That(m.Data[0xBC] & 0x80, Is.EqualTo(0x80), "TWINT");
        Assert.That(m.PortD.GetPinState(1), Is.EqualTo(PinState.Low), "SDA");
        Assert.That(m.PortD.GetPinState(0), Is.EqualTo(PinState.Low), "SCL");
    }

    // ── PVOV = TXDn ────────────────────────────────────────────────────────────────────────────────────
    [TestCase('E', 1, 0xC1, 0xC6, Description = "Table 13-17 PE1: PVOV = TXD0")]
    [TestCase('D', 3, 0xC9, 0xCE, Description = "Table 13-14 PD3: PVOV = TXD1")]
    [TestCase('H', 1, 0xD1, 0xD6, Description = "Table 13-26 PH1: PVOV = TXD2")]
    [TestCase('J', 1, 0x131, 0x136, Description = "Table 13-29 PJ1: PVOV = TXD3")]
    public void Txd_CarriesTheFrame(char port, int pin, int ucsrb, int udr)
    {
        var m = new ArduinoMegaSimulation();
        var low = 0;
        Port(m, port).AddListener((value, _) => { if ((value & 1 << pin) == 0) low++; });
        Write(m, $"0x{ucsrb:X}=08 0x{udr:X}=00");
        m.RunCycles(400);
        Assert.That(low, Is.GreaterThan(0), "the start bit and the zeros went out on the pin");
        Assert.That(Port(m, port).GetPinState((byte)pin), Is.EqualTo(PinState.High), "idle again");
    }

    [Test(Description = "Table 13-8 PB2: PVOE = SPE • MSTR, PVOV = SPI MSTR OUTPUT: a master sends 0x00 on MOSI though PORTB2 is one")]
    public void Mosi_CarriesTheByte()
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, true);
        var low = 0;
        m.PortB.AddListener((value, _) => { if ((value & 0x04) == 0) low++; });
        Write(m, "0x24=06 0x25=04 0x4C=50 0x4E=00");
        m.RunCycles(100);
        Assert.That(low, Is.GreaterThan(0));
    }

    // ── DI: the inputs of the alternate functions ─────────────────────────────────────────────────────
    [TestCase('B', 0, 0x6B, 0x01, 0, Description = "Table 13-8 PB0: DI = PCINT0 INPUT")]
    [TestCase('B', 7, 0x6B, 0x80, 0, Description = "Table 13-7 PB7: DI = PCINT7 INPUT")]
    [TestCase('E', 0, 0x6C, 0x01, 1, Description = "Table 13-17 PE0: DI = PCINT8 INPUT")]
    [TestCase('J', 0, 0x6C, 0x02, 1, Description = "Table 13-29 PJ0: DI = PCINT9 INPUT")]
    [TestCase('J', 3, 0x6C, 0x10, 1, Description = "Table 13-29 PJ3: DI = PCINT12 INPUT")]
    [TestCase('J', 6, 0x6C, 0x80, 1, Description = "Table 13-28 PJ6: DI = PCINT15 INPUT")]
    [TestCase('K', 0, 0x6D, 0x01, 2, Description = "Table 13-32 PK0: DI = PCINT16 INPUT")]
    [TestCase('K', 7, 0x6D, 0x80, 2, Description = "Table 13-31 PK7: DI = PCINT23 INPUT")]
    public void PinChangeInput(char port, int pin, int pcmsk, int bit, int pcie)
    {
        var m = new ArduinoMegaSimulation();
        Port(m, port).SetPinValue((byte)pin, false);
        Write(m, $"0x{pcmsk:X}={bit:X2} 0x3B=07");
        Port(m, port).SetPinValue((byte)pin, true);
        m.RunCycles(4);
        Assert.That(m.Data[0x3B], Is.EqualTo(1 << pcie));
    }

    [TestCase('D', 0, 0x69, 0x03, 0, Description = "Table 13-14 PD0: DI = INT0 INPUT")]
    [TestCase('D', 1, 0x69, 0x0C, 1, Description = "Table 13-14 PD1: DI = INT1 INPUT")]
    [TestCase('D', 2, 0x69, 0x30, 2, Description = "Table 13-14 PD2: DI = INT2 INPUT")]
    [TestCase('D', 3, 0x69, 0xC0, 3, Description = "Table 13-14 PD3: DI = INT3 INPUT")]
    [TestCase('E', 4, 0x6A, 0x03, 4, Description = "Table 13-16 PE4: DI = INT4 INPUT")]
    [TestCase('E', 5, 0x6A, 0x0C, 5, Description = "Table 13-16 PE5: DI = INT5 INPUT")]
    [TestCase('E', 6, 0x6A, 0x30, 6, Description = "Table 13-16 PE6: DI = INT6 INPUT (the table prints INT7 INPUT/T3 INPUT)")]
    [TestCase('E', 7, 0x6A, 0xC0, 7, Description = "Table 13-16 PE7: DI = INT7 INPUT")]
    public void ExternalInterruptInput(char port, int pin, int eicr, int rising, int n)
    {
        var m = new ArduinoMegaSimulation();
        Port(m, port).SetPinValue((byte)pin, false);
        Write(m, $"0x{eicr:X}={rising:X2} 0x3C=FF");
        Port(m, port).SetPinValue((byte)pin, true);
        m.RunCycles(4);
        Assert.That(m.Data[0x3C], Is.EqualTo(1 << n));
    }

    [TestCase('D', 7, 0x45, 0x46, Description = "Table 13-13 PD7: DI = T0 INPUT")]
    [TestCase('D', 6, 0x81, 0x84, Description = "Table 13-13 PD6: DI = T1 INPUT")]
    [TestCase('E', 6, 0x91, 0x94, Description = "Table 13-16 PE6: DI = T3 INPUT")]
    [TestCase('H', 7, 0xA1, 0xA4, Description = "Table 13-25 PH7: DI = T4 INPUT")]
    [TestCase('L', 2, 0x121, 0x124, Description = "Table 13-35 PL2: DI = T5 INPUT")]
    public void TimerClockInput(char port, int pin, int tccrb, int tcnt)
    {
        var m = new ArduinoMegaSimulation();
        Port(m, port).SetPinValue((byte)pin, false);
        Write(m, $"0x{tccrb:X}=07");
        for (var i = 0; i < 3; i++) {
            Port(m, port).SetPinValue((byte)pin, true);
            m.RunCycles(4);
            Port(m, port).SetPinValue((byte)pin, false);
            m.RunCycles(4);
        }
        Assert.That(m.Cpu.ReadData((ushort)tcnt), Is.EqualTo(3));
    }

    [TestCase('D', 4, 0x81, 0x36, Description = "Table 13-13 PD4: DI = ICP1 INPUT")]
    [TestCase('E', 7, 0x91, 0x38, Description = "Table 13-16 PE7: DI = ICP3 INPUT")]
    [TestCase('L', 0, 0xA1, 0x39, Description = "Table 13-35 PL0: DI = ICP4 INPUT")]
    [TestCase('L', 1, 0x121, 0x3A, Description = "Table 13-35 PL1: DI = ICP5 INPUT")]
    public void InputCaptureInput(char port, int pin, int tccrb, int tifr)
    {
        var m = new ArduinoMegaSimulation();
        Port(m, port).SetPinValue((byte)pin, false);
        Write(m, $"0x{tccrb:X}=41 0x{tifr:X}=FF");
        Port(m, port).SetPinValue((byte)pin, true);
        m.RunCycles(8);
        Assert.That(m.Data[tifr] & 0x20, Is.EqualTo(0x20));
    }

    // 16 cycles a bit (UBRR 0, U2X clear): idle, start, 0x5A LSB first, stop
    [TestCase('E', 0, 0xC1, 0xC0, 0xC6, Description = "Table 13-17 PE0: DI = RXD0")]
    [TestCase('D', 2, 0xC9, 0xC8, 0xCE, Description = "Table 13-14 PD2: DI = INT2 INPUT/RXD1")]
    [TestCase('H', 0, 0xD1, 0xD0, 0xD6, Description = "Table 13-26 PH0: DI = RXD2")]
    [TestCase('J', 0, 0x131, 0x130, 0x136, Description = "Table 13-29 PJ0: DI = PCINT9 INPUT RXD3")]
    public void ReceiverInput(char port, int pin, int ucsrb, int ucsra, int udr)
    {
        var m = new ArduinoMegaSimulation();
        var p = Port(m, port);
        p.SetPinValue((byte)pin, true);
        Write(m, $"0x{ucsrb:X}=10");
        m.RunCycles(40);
        var frame = new[] { 0 }.Concat(Enumerable.Range(0, 8).Select(i => (0x5A >> i) & 1)).Concat([1]);
        foreach (var b in frame) {
            p.SetPinValue((byte)pin, b == 1);
            m.RunCycles(16);
        }
        m.RunCycles(32);
        Assert.That(m.Data[ucsra] & 0x80, Is.EqualTo(0x80), "RXCn");
        Assert.That(m.Cpu.ReadData((ushort)udr), Is.EqualTo(0x5A));
    }

    // Synchronous slave, UCPOL 0: RxD sampled on the falling XCK edge
    [TestCase('E', 2, 'E', 0, 0xC1, 0xC2, 0xC6, Description = "Table 13-17 PE2: DI = XCK0 INPUT")]
    [TestCase('D', 5, 'D', 2, 0xC9, 0xCA, 0xCE, Description = "Table 13-13 PD5: DI = XCK1 INPUT")]
    [TestCase('H', 2, 'H', 0, 0xD1, 0xD2, 0xD6, Description = "Table 13-26 PH2: DI = XC2K INPUT (XCK2)")]
    [TestCase('J', 2, 'J', 0, 0x131, 0x132, 0x136, Description = "Table 13-29 PJ2: DI = XCK3 INPUT")]
    public void ClockInput(char xport, int xpin, char rport, int rpin, int ucsrb, int ucsrc, int udr)
    {
        var m = new ArduinoMegaSimulation();
        var x = Port(m, xport);
        var r = Port(m, rport);
        x.SetPinValue((byte)xpin, false);
        r.SetPinValue((byte)rpin, true);
        Write(m, $"0x{ucsrc:X}=46 0x{ucsrb:X}=10");
        var frame = new[] { 0 }.Concat(Enumerable.Range(0, 8).Select(i => (0xC3 >> i) & 1)).Concat([1]);
        foreach (var b in frame) {
            r.SetPinValue((byte)rpin, b == 1);
            m.RunCycles(8);
            x.SetPinValue((byte)xpin, true);
            m.RunCycles(8);
            x.SetPinValue((byte)xpin, false);
            m.RunCycles(8);
        }
        m.RunCycles(16);
        Assert.That(m.Cpu.ReadData((ushort)udr), Is.EqualTo(0xC3));
    }

    [Test(Description = "DI '-' or '0' (Tables 13-10/11 PC7:0, 13-19 PF7:4, 13-20 PF3:0, 13-22 PG5:4, 13-23 PG3:0, 13-25 PH6:4, 13-26 PH3 and PH1, 13-28 PJ7, 13-34 PL7:3, 13-17 PE3 and PE1): no alternate function takes the pin")]
    public void NoDigitalInputFunction()
    {
        var m = new ArduinoMegaSimulation();
        // Every interrupt source of the pins: INT7:0 on any change, every PCMSK bit, the timers on their T pins with ICP
        Write(m, "0x69=55 0x6A=55 0x6B=FF 0x6C=FF 0x6D=FF 0x45=07 0x81=47 0x91=47 0xA1=47 0x121=47 0x35=FF 0x36=FF 0x37=FF 0x38=FF 0x39=FF 0x3A=FF 0x3B=07 0x3C=FF");
        var pins = new (char Port, byte Mask)[] { ('C', 0xFF), ('F', 0xFF), ('G', 0x3F), ('H', 0x7A), ('J', 0x80), ('L', 0xF8), ('E', 0x0A) };
        for (var round = 0; round < 2; round++)
            foreach (var (port, mask) in pins)
                for (byte i = 0; i < 8; i++)
                    if ((mask & 1 << i) != 0) {
                        Port(m, port).SetPinValue(i, round == 0);
                        m.RunCycles(4);
                    }
        for (var flag = 0x35; flag <= 0x3C; flag++) Assert.That(m.Data[flag], Is.Zero, $"flags at 0x{flag:X}");
        Assert.That(m.Data[0x46], Is.Zero, "TCNT0");
    }
}
