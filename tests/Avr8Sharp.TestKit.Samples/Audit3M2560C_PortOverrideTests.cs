using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q), 13.3 Alternate Port Functions: the "Overriding Signals for Alternate Functions" tables of ports A
/// to L, row by row, on the Mega preset. Each case drives the owner of the alternate function far enough to show the
/// override (or its absence) at the pin: GetPinState for the driver and pull-up, PINx for the digital input.
/// </summary>
[TestFixture]
public class Audit3M2560C_PortOverrideTests
{
    internal static GpioPort Port(ArduinoMegaSimulation m, char p) => p switch {
        'A' => m.PortA, 'B' => m.PortB, 'C' => m.PortC, 'D' => m.PortD, 'E' => m.PortE, 'F' => m.PortF,
        'G' => m.PortG, 'H' => m.PortH, 'J' => m.PortJ, 'K' => m.PortK, 'L' => m.PortL,
        _ => throw new ArgumentException(p.ToString()),
    };

    internal static int PinAddr(char p) => p switch {
        'A' => 0x20, 'B' => 0x23, 'C' => 0x26, 'D' => 0x29, 'E' => 0x2C, 'F' => 0x2F, 'G' => 0x32,
        'H' => 0x100, 'J' => 0x103, 'K' => 0x106, 'L' => 0x109,
        _ => throw new ArgumentException(p.ToString()),
    };

    internal static string Ddr(char p) => $"0x{PinAddr(p) + 1:X}";
    internal static string Prt(char p) => $"0x{PinAddr(p) + 2:X}";

    // "addr=value addr=value": each written as the firmware would, a cycle apart
    internal static void Write(ArduinoMegaSimulation m, string writes)
    {
        foreach (var w in writes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) {
            var kv = w.Split('=');
            m.Cpu.WriteData((ushort)Convert.ToInt32(kv[0], 16), (byte)Convert.ToInt32(kv[1], 16));
            m.RunCycles(1);
        }
        m.RunCycles(4);
    }

    // ext: -1 nothing outside, 0 or 1 a level driven on the pin. state: "" not checked. pinBit: -1 not checked
    internal static ArduinoMegaSimulation Check(char port, int pin, string writes, int ext, string state, int pinBit, ArduinoMegaSimulation? mega = null)
    {
        var m = mega ?? new ArduinoMegaSimulation();
        if (ext >= 0) Port(m, port).SetPinValue((byte)pin, ext == 1);
        Write(m, writes);
        if (state != "")
            Assert.That(Port(m, port).GetPinState((byte)pin), Is.EqualTo(Enum.Parse<PinState>(state)), $"P{port}{pin} state after '{writes}'");
        if (pinBit >= 0)
            Assert.That((m.Cpu.ReadData((ushort)PinAddr(port)) >> pin) & 1, Is.EqualTo(pinBit), $"PIN{port}{pin} after '{writes}'");
        return m;
    }

    // A pin whose row is 0 (PUOE..PVOV, DIEOE) behaves as a plain port pin with its alternate function active
    internal static void PlainIo(char port, int pin, string activation)
    {
        var bit = $"0x{1 << pin:X2}";
        Check(port, pin, $"{activation} {Ddr(port)}=00 {Prt(port)}={bit}", -1, "InputPullup", -1);
        Check(port, pin, $"{activation} {Ddr(port)}=00 {Prt(port)}={bit} 0x55=10", -1, "Input", -1);
        Check(port, pin, $"{activation} {Ddr(port)}={bit} {Prt(port)}={bit}", -1, "High", -1);
        Check(port, pin, $"{activation} {Ddr(port)}={bit} {Prt(port)}=00", -1, "Low", -1);
        Check(port, pin, $"{activation} {Ddr(port)}=00 {Prt(port)}=00", 1, "Input", 1);
        Check(port, pin, $"{activation} {Ddr(port)}=00 {Prt(port)}=00", 0, "Input", 0);
    }

    // PVOE = OCnx ENABLE, PVOV = OCnx; PUOE, PUOV, DDOE, DDOV = 0: the pin needs DDxn ("The pin has to be configured as an output")
    internal static void TimerOutput(char port, int pin, string comSet, string comClear, string foc)
    {
        var bit = $"0x{1 << pin:X2}";
        Check(port, pin, $"{Ddr(port)}={bit} {Prt(port)}=00 {comSet} {foc}", -1, "High", 1);
        Check(port, pin, $"{Ddr(port)}={bit} {Prt(port)}={bit} {comClear} {foc}", -1, "Low", 0);
        Check(port, pin, $"{Ddr(port)}=00 {Prt(port)}={bit} {comSet} {foc}", -1, "InputPullup", -1);
        Check(port, pin, $"{Ddr(port)}=00 {Prt(port)}=00 {comSet} {foc}", 0, "Input", 0);
    }

    // ── Port A, Tables 13-4 (PA7:4) and 13-5 (PA3:0) ──────────────────────────────────────────────────
    [TestCase(6, Description = "Table 13-4 PA6: PUOE = SRE, PUOV = ~(WR | ADA) • PORTA6 • !PUD: between accesses the pull-up follows PORTA6 whatever DDA6")]
    [TestCase(1, Description = "Table 13-5 PA1: PUOE = SRE, PUOV = ~(WR | ADA) • PORTA1 • !PUD: between accesses the pull-up follows PORTA1 whatever DDA1")]
    public void PortA_SrePullUpAndDirection(int pin)
    {
        var bit = $"0x{1 << pin:X2}";
        Check('A', pin, $"0x21=FF 0x22={bit} 0x74=80", -1, "InputPullup", -1);
        Check('A', pin, $"0x21=FF 0x22={bit} 0x55=10 0x74=80", -1, "Input", -1);
        Check('A', pin, "0x21=FF 0x22=00 0x74=80", -1, "Input", -1);
        // DIEOE = 0: the digital input stays on, PINA reads the bus (DI = Dn INPUT)
        Check('A', pin, "0x21=00 0x22=00 0x74=80", 1, "Input", 1);
        Check('A', pin, "0x21=00 0x22=00 0x74=80", 0, "Input", 0);
    }

    // ── Port B, Table 13-7 (PB7:4) ─────────────────────────────────────────────────────────────────────
    [TestCase('B', 7, "0x44=C0", "0x44=80", "0x45=80", Description = "Table 13-7 PB7: PVOE = OC0A ENABLE, PVOV = OC0A; PUOE..DDOV 0")]
    [TestCase('B', 7, "0x80=0C", "0x80=08", "0x82=20", Description = "Table 13-7 PB7: PVOE = OC1C ENABLE, PVOV = OC1C; PUOE..DDOV 0")]
    [TestCase('B', 6, "0x80=30", "0x80=20", "0x82=40", Description = "Table 13-7 PB6: PVOE = OC1B ENABLE, PVOV = OC1B; PUOE..DDOV 0")]
    [TestCase('B', 5, "0x80=C0", "0x80=80", "0x82=80", Description = "Table 13-7 PB5: PVOE = OC1A ENABLE, PVOV = OC1A; PUOE..DDOV 0")]
    [TestCase('B', 4, "0xB0=C0", "0xB0=80", "0xB1=80", Description = "Table 13-7 PB4: PVOE = OC2A ENABLE, PVOV = OC2A; PUOE..DDOV 0")]
    // Table 13-16, 13-17
    [TestCase('E', 5, "0x90=0C", "0x90=08", "0x92=20", Description = "Table 13-16 PE5: PVOE = OC3C ENABLE, PVOV = OC3C; PUOE..DDOV 0")]
    [TestCase('E', 4, "0x90=30", "0x90=20", "0x92=40", Description = "Table 13-16 PE4: PVOE = OC3B ENABLE, PVOV = OC3B; PUOE..DDOV 0")]
    [TestCase('E', 3, "0x90=C0", "0x90=80", "0x92=80", Description = "Table 13-15 and 13.3.5 PE3: OC3A (Table 13-17 prints OC3B ENABLE / OC3B); PUOE..DDOV 0")]
    // Table 13-22
    [TestCase('G', 5, "0x44=30", "0x44=20", "0x45=40", Description = "Table 13-22 PG5: PVOE = OC0B Enable, PVOV = OC0B")]
    // Tables 13-25, 13-26
    [TestCase('H', 6, "0xB0=30", "0xB0=20", "0xB1=40", Description = "Table 13-25 PH6: PVOE = OC2B ENABLE, PVOV = OC2B; PUOE..DDOV 0")]
    [TestCase('H', 5, "0xA0=0C", "0xA0=08", "0xA2=20", Description = "Table 13-25 PH5: PVOE = OC4C ENABLE, PVOV = OC4C; PUOE..DDOV 0")]
    [TestCase('H', 4, "0xA0=30", "0xA0=20", "0xA2=40", Description = "Table 13-25 PH4: PVOE = OC4B ENABLE, PVOV = OC4B; PUOE..DDOV 0")]
    [TestCase('H', 3, "0xA0=C0", "0xA0=80", "0xA2=80", Description = "Table 13-26 PH3: PVOE = OC4A ENABLE, PVOV = OC4A; PUOE..DDOV 0")]
    // Tables 13-34, 13-35
    [TestCase('L', 5, "0x120=0C", "0x120=08", "0x122=20", Description = "Table 13-34 PL5: PVOE = OC5C ENABLE, PVOV = OC5C; PUOE..DDOV 0")]
    [TestCase('L', 4, "0x120=30", "0x120=20", "0x122=40", Description = "Table 13-34 PL4: PVOE = OC5B ENABLE, PVOV = OC5B; PUOE..DDOV 0")]
    [TestCase('L', 3, "0x120=C0", "0x120=80", "0x122=80", Description = "Table 13-35 PL3: PVOE = OC5A ENABLE, PVOV = OC5A; PUOE..DDOV 0")]
    public void TimerOutputs(char port, int pin, string comSet, string comClear, string foc) => TimerOutput(port, pin, comSet, comClear, foc);

    [Test(Description = "Table 13-17 prints PVOE = OC3B ENABLE, PVOV = OC3B on PE3; Table 13-15 and 13.3.5 put OC3A there: OC3B drives PE4 only")]
    public void PortE3_IsNotOc3B()
    {
        Check('E', 3, "0x2D=18 0x2E=00 0x90=30 0x92=40", -1, "Low", -1);
        Check('E', 4, "0x2D=18 0x2E=00 0x90=30 0x92=40", -1, "High", -1);
    }

    // ── Pins whose override rows are all 0 with their alternate function active ───────────────────────
    [TestCase('B', 7, "0x6B=80 0x68=01", Description = "Table 13-7 PB7 with PCINT7 enabled and no compare output: PUOE..PVOV 0")]
    [TestCase('B', 4, "0x6B=10 0x68=01", Description = "Table 13-7 PB4 with PCINT4 enabled: PUOE..PVOV 0")]
    [TestCase('D', 7, "0x45=07", Description = "Table 13-13 PD7 with T0 clocking Timer/Counter0: all rows 0, DI = T0 INPUT")]
    [TestCase('D', 6, "0x81=07", Description = "Table 13-13 PD6 with T1 clocking Timer/Counter1: all rows 0, DI = T1 INPUT")]
    [TestCase('D', 4, "0x81=41", Description = "Table 13-13 PD4 (ICP1) with Timer/Counter1 running, ICES1 set: all rows 0, DI = ICP1 INPUT")]
    [TestCase('D', 5, "0xC9=18", Description = "Table 13-13 PD5 (XCK1) with USART1 asynchronous: XCK1 OUTPUT ENABLE false, PD5 a port pin")]
    [TestCase('E', 7, "0x91=41 0x6A=C0", Description = "Table 13-16 PE7 (INT7, ICP3): PUOE..PVOV 0")]
    [TestCase('E', 6, "0x91=07 0x6A=30", Description = "Table 13-16 PE6 (INT6, T3): PUOE..PVOV 0")]
    [TestCase('E', 2, "0xC1=18", Description = "Table 13-17 PE2 (XCK0) with USART0 asynchronous: XCK0 OUTPUT ENABLE false")]
    [TestCase('E', 3, "0x90=00", Description = "Table 13-17 PE3 without a compare output: PUOE..PVOV 0, DIEOE 0")]
    [TestCase('F', 3, "", Description = "Table 13-20 PF3: all rows 0")]
    [TestCase('F', 0, "", Description = "Table 13-20 PF0: all rows 0")]
    [TestCase('H', 7, "0xA1=07", Description = "Table 13-25 PH7 with T4 clocking Timer/Counter4: all rows 0, DI = T4 INPUT")]
    [TestCase('H', 2, "0xD1=18", Description = "Table 13-26 PH2 (XCK2) with USART2 asynchronous")]
    [TestCase('J', 7, "0x6C=FF 0x68=02", Description = "Table 13-28 PJ7: all rows 0, no pin change interrupt")]
    [TestCase('J', 5, "0x6C=40 0x68=02", Description = "Table 13-28 PJ5 with PCINT14 enabled: PUOE..PVOV 0")]
    [TestCase('J', 3, "0x6C=10 0x68=02", Description = "Table 13-29 PJ3 with PCINT12 enabled: PUOE..PVOV 0")]
    [TestCase('J', 2, "0x6C=08 0x68=02 0x131=18", Description = "Table 13-29 PJ2 with PCINT11 enabled and USART3 asynchronous")]
    [TestCase('K', 7, "0x6D=80 0x68=04", Description = "Table 13-31 PK7 with PCINT23 enabled: PUOE..PVOV 0")]
    [TestCase('K', 0, "0x6D=01 0x68=04", Description = "Table 13-32 PK0 with PCINT16 enabled: PUOE..PVOV 0")]
    [TestCase('L', 7, "", Description = "Table 13-34 PL7: PUOE, PUOV 0, the rest '-'")]
    [TestCase('L', 6, "", Description = "Table 13-34 PL6: PUOE, PUOV 0, the rest '-'")]
    [TestCase('L', 2, "0x121=07", Description = "Table 13-35 PL2 with T5 clocking Timer/Counter5: all rows 0, DI = T5 INPUT")]
    [TestCase('L', 1, "0x121=41", Description = "Table 13-35 PL1 (ICP5) with Timer/Counter5 running: all rows 0")]
    [TestCase('L', 0, "0xA1=41", Description = "Table 13-35 PL0 (ICP4) with Timer/Counter4 running: all rows 0")]
    [TestCase('L', 5, "0x120=00", Description = "Table 13-34 PL5 without a compare output: plain pin (DIEOE 0)")]
    [TestCase('H', 6, "0xB0=00", Description = "Table 13-25 PH6 without a compare output: plain pin (DIEOE 0)")]
    public void PlainPinsWithTheFunctionActive(char port, int pin, string activation) => PlainIo(port, pin, activation);

    [TestCase(Description = "Table 13-20: PF3:0 keep no override while JTAG takes PF7:4")]
    public void PortF3To0_WithJtag()
    {
        var m = new ArduinoMegaSimulation();
        m.SelfProgramming.HighFuse = 0x98;
        m.Reset();
        Check('F', 3, "0x30=0F 0x31=0A", -1, "High", -1, m);
        Assert.That(m.PortF.GetPinState(2), Is.EqualTo(PinState.Low));
    }

    // ── Port B, Table 13-8 (PB3:0), the SPI ───────────────────────────────────────────────────────────
    [Test(Description = "Table 13-8 PB3: PUOE = SPE • MSTR, PUOV = PORTB3 • !PUD, DDOE = SPE • MSTR, DDOV = 0: a master's MISO is an input whatever DDB3, pull-up from PORTB3")]
    public void PortB3_Master()
    {
        Check('B', 3, "0x24=08 0x25=08 0x4C=50", -1, "InputPullup", -1);
        Check('B', 3, "0x24=08 0x25=08 0x55=10 0x4C=50", -1, "Input", -1);
        Check('B', 3, "0x24=08 0x25=00 0x4C=50", 1, "Input", 1);
    }

    [Test(Description = "Table 13-8 PB3 in slave mode: PUOE and DDOE 0 (DDB3 decides, SS low), PVOE = SPE • !MSTR, PVOV = SPI SLAVE OUTPUT")]
    public void PortB3_Slave()
    {
        Check('B', 3, "0x24=00 0x25=08 0x4C=40", -1, "InputPullup", -1, Ss(low: true));
        // SPDR's MSB is on MISO, not PORTB3
        Check('B', 3, "0x24=08 0x25=08 0x4C=40 0x4E=00", -1, "Low", -1, Ss(low: true));
        Check('B', 3, "0x24=08 0x25=00 0x4C=40 0x4E=FF", -1, "High", -1, Ss(low: true));
    }

    private static ArduinoMegaSimulation Ss(bool low)
    {
        var m = new ArduinoMegaSimulation();
        m.PortB.SetPinValue(0, !low);
        return m;
    }

    [TestCase(2, Description = "Table 13-8 PB2 (MOSI): PUOE = DDOE = SPE • !MSTR, PUOV = PORTB2 • !PUD, DDOV = 0 in slave mode")]
    [TestCase(1, Description = "Table 13-8 PB1 (SCK): PUOE = DDOE = SPE • !MSTR, PUOV = PORTB1 • !PUD, DDOV = 0 in slave mode")]
    [TestCase(0, Description = "Table 13-8 PB0 (SS): PUOE = DDOE = SPE • !MSTR, PUOV = PORTB0 • !PUD, DDOV = 0 in slave mode")]
    public void PortB2To0_Slave(int pin)
    {
        Check('B', pin, "0x24=07 0x25=07 0x4C=40", -1, "InputPullup", -1);
        Check('B', pin, "0x24=07 0x25=07 0x55=10 0x4C=40", -1, "Input", -1);
        Check('B', pin, "0x24=07 0x25=00 0x4C=40", -1, "Input", -1);
    }

    [Test(Description = "Table 13-8 PB1 master: DDOE 0 (DDB1 decides), PVOE = SPE • MSTR, PVOV = SCK OUTPUT (idle at CPOL, not PORTB1)")]
    public void PortB1_Master()
    {
        Check('B', 1, "0x24=02 0x25=00 0x4C=58", -1, "High", -1, Ss(low: false));
        Check('B', 1, "0x24=02 0x25=02 0x4C=50", -1, "Low", -1, Ss(low: false));
        Check('B', 1, "0x24=00 0x25=02 0x4C=50", -1, "InputPullup", -1, Ss(low: false));
    }

    [Test(Description = "Table 13-8 PB0 master: PUOE, DDOE, PVOE 0: SS is a port pin")]
    public void PortB0_Master()
    {
        Check('B', 0, "0x24=01 0x25=01 0x4C=50", -1, "High", -1);
        Check('B', 0, "0x24=01 0x25=00 0x4C=50", -1, "Low", -1);
        Check('B', 0, "0x24=00 0x25=01 0x4C=50", -1, "InputPullup", -1);
    }

    [Test(Description = "Table 13-8 PB2 master: DDOE 0 (DDB2 decides); with DDB2 clear MOSI is an input with the pull-up of PORTB2")]
    public void PortB2_MasterInput() => Check('B', 2, "0x24=00 0x25=04 0x4C=50", -1, "InputPullup", -1, Ss(low: false));

    // ── Port C, Tables 13-10 and 13-11 ─────────────────────────────────────────────────────────────────
    [TestCase(7, 1, Description = "Table 13-10 PC7: PUOE = DDOE = PVOE = SRE • (XMM<1), PUOV 0, DDOV 1, PVOV A15")]
    [TestCase(6, 2, Description = "Table 13-10 PC6: SRE • (XMM<2)")]
    [TestCase(5, 3, Description = "Table 13-10 PC5: SRE • (XMM<3)")]
    [TestCase(4, 4, Description = "Table 13-10 PC4: SRE • (XMM<4)")]
    [TestCase(3, 5, Description = "Table 13-11 PC3: SRE • (XMM<5)")]
    [TestCase(2, 6, Description = "Table 13-11 PC2: SRE • (XMM<6)")]
    [TestCase(1, 7, Description = "Table 13-11 PC1: SRE • (XMM<7)")]
    [TestCase(0, 7, Description = "Table 13-11 PC0: SRE • (XMM<7)")]
    public void PortC_XmmThreshold(int pin, int k)
    {
        var bit = $"0x{1 << pin:X2}";
        // Taken: driven with the address (0 before any access) whatever DDRC and PORTC, no pull-up
        Check('C', pin, $"0x27=00 0x28={bit} 0x75={k - 1:X2} 0x74=80", -1, "Low", 0);
        // Released by XMM: a port pin
        Check('C', pin, $"0x27=00 0x28={bit} 0x75={k:X2} 0x74=80", -1, "InputPullup", -1);
        Check('C', pin, $"0x27={bit} 0x28={bit} 0x75={k:X2} 0x74=80", -1, "High", -1);
        Check('C', pin, $"0x27=00 0x28=00 0x75={k:X2} 0x74=80", 1, "Input", 1);
    }

    // ── Port D, Table 13-14 ────────────────────────────────────────────────────────────────────────────
    // USART n: TXD port/pin, RXD port/pin, UCSRnB
    [TestCase('D', 3, "0xC9", Description = "Table 13-14 PD3: PUOE = DDOE = PVOE = TXEN1, PUOV 0, DDOV 1, PVOV TXD1 (idle high)")]
    [TestCase('E', 1, "0xC1", Description = "Table 13-17 PE1: PUOE = DDOE = PVOE = TXEN0, PUOV 0, DDOV 1, PVOV TXD0")]
    [TestCase('H', 1, "0xD1", Description = "Table 13-26 PH1: PUOE = DDOE = PVOE = TXEN2, PUOV 0, DDOV 1, PVOV TXD2")]
    [TestCase('J', 1, "0x131", Description = "Table 13-29 PJ1: PUOE = DDOE = PVOE = TXEN3, PUOV 0, DDOV 1, PVOV TXD3")]
    public void Txd(char port, int pin, string ucsrb)
    {
        var bit = $"0x{1 << pin:X2}";
        Check(port, pin, $"{Ddr(port)}=00 {Prt(port)}=00 {ucsrb}=08", -1, "High", 1);
        Check(port, pin, $"{Ddr(port)}=00 {Prt(port)}={bit} {ucsrb}=08", -1, "High", 1);
        // TXEN cleared gives the pin back
        Check(port, pin, $"{Ddr(port)}=00 {Prt(port)}={bit} {ucsrb}=08 {ucsrb}=00", -1, "InputPullup", -1);
    }

    [TestCase('D', 2, "0xC9", Description = "Table 13-14 PD2: PUOE = DDOE = RXEN1, PUOV = PORTD2 • !PUD, DDOV 0, PVOE 0")]
    [TestCase('E', 0, "0xC1", Description = "Table 13-17 PE0: PUOE = DDOE = RXEN0, PUOV = PORTE0 • !PUD, DDOV 0, PVOE 0")]
    [TestCase('H', 0, "0xD1", Description = "Table 13-26 PH0: PUOE = DDOE = RXEN2, PUOV = PORTH0 • !PUD, DDOV 0, PVOE 0")]
    [TestCase('J', 0, "0x131", Description = "Table 13-29 PJ0: PUOE = DDOE = RXEN3, PUOV = PORTJ0 • !PUD, DDOV 0, PVOE 0")]
    public void Rxd(char port, int pin, string ucsrb)
    {
        var bit = $"0x{1 << pin:X2}";
        Check(port, pin, $"{Ddr(port)}={bit} {Prt(port)}={bit} {ucsrb}=10", -1, "InputPullup", -1);
        Check(port, pin, $"{Ddr(port)}={bit} {Prt(port)}={bit} 0x55=10 {ucsrb}=10", -1, "Input", -1);
        Check(port, pin, $"{Ddr(port)}={bit} {Prt(port)}=00 {ucsrb}=10", 1, "Input", 1);
    }

    [TestCase('D', 5, "0xCA", Description = "Table 13-13 PD5: DDOE = PVOE = XCK1 OUTPUT ENABLE, DDOV 1, PVOV XCK1 OUTPUT")]
    [TestCase('E', 2, "0xC2", Description = "Table 13-17 PE2: DDOE = PVOE = XCK0 OUTPUT ENABLE, DDOV 1, PVOV XCK0 OUTPUT")]
    [TestCase('H', 2, "0xD2", Description = "Table 13-26 PH2: DDOE = PVOE = XCK2 OUTPUT ENABLE, DDOV 1, PVOV XCK2")]
    [TestCase('J', 2, "0x132", Description = "Table 13-29 PJ2: DDOE = PVOE = XCK3 OUTPUT ENABLE, DDOV 1, PVOV XCK3")]
    public void XckOutput(char port, int pin, string ucsrc)
    {
        var bit = $"0x{1 << pin:X2}";
        // UBRRnH = 0x0F: the master's clock (which runs whether or not a frame goes out) keeps its idle level for 8192 cycles
        var ubrrh = $"0x{Convert.ToInt32(ucsrc, 16) + 3:X}=0F";
        // Synchronous master (DDR set): the USART's clock, idle at UCPOL, not PORTxn
        Check(port, pin, $"{ubrrh} {Ddr(port)}={bit} {Prt(port)}=00 {ucsrc}=47", -1, "High", -1);
        Check(port, pin, $"{ubrrh} {Ddr(port)}={bit} {Prt(port)}={bit} {ucsrc}=46", -1, "Low", -1);
        // DDR clear: no output enable, a slave's clock input with the pull-up of PORTxn (PUOE 0)
        Check(port, pin, $"{ubrrh} {Ddr(port)}=00 {Prt(port)}={bit} {ucsrc}=47", -1, "InputPullup", -1);
    }

    [TestCase(1, Description = "Table 13-14 PD1 (SDA): PUOE = DDOE = PVOE = TWEN, PUOV = PORTD1 • !PUD, PVOV 0; released (SDA_OUT high) the pin is an input whatever DDD1")]
    [TestCase(0, Description = "Table 13-14 PD0 (SCL): PUOE = DDOE = PVOE = TWEN, PUOV = PORTD0 • !PUD, PVOV 0; released (SCL_OUT high) the pin is an input whatever DDD0")]
    public void Twi(int pin)
    {
        var bit = $"0x{1 << pin:X2}";
        Check('D', pin, $"0x2A={bit} 0x2B={bit} 0xBC=04", -1, "InputPullup", -1);
        Check('D', pin, $"0x2A={bit} 0x2B={bit} 0x55=10 0xBC=04", -1, "Input", -1);
        Check('D', pin, $"0x2A={bit} 0x2B=00 0xBC=04", -1, "Input", -1);
    }

    // ── Port F, Table 13-19 (JTAG) ─────────────────────────────────────────────────────────────────────
    private static ArduinoMegaSimulation Jtag()
    {
        var m = new ArduinoMegaSimulation();
        m.SelfProgramming.HighFuse = 0x98;
        m.Reset();
        return m;
    }

    [TestCase(7, "InputPullup", Description = "Table 13-19 PF7 (TDI): PUOE JTAGEN, PUOV 1; DDOE JTAGEN, DDOV 0; DIEOE JTAGEN, DIEOV 0")]
    [TestCase(6, "Input", Description = "Table 13-19 PF6 (TDO): PUOE JTAGEN, PUOV 0; DDOE JTAGEN, DDOV SHIFT_IR + SHIFT_DR (0 outside shifting); DIEOE JTAGEN, DIEOV 0")]
    [TestCase(5, "InputPullup", Description = "Table 13-19 PF5 (TMS): PUOE JTAGEN, PUOV 1; DDOE JTAGEN, DDOV 0; DIEOE JTAGEN, DIEOV 0")]
    [TestCase(4, "InputPullup", Description = "Table 13-19 PF4 (TCK): PUOE JTAGEN, PUOV 1; DDOE JTAGEN, DDOV 0; DIEOE JTAGEN, DIEOV 0")]
    public void PortF_Jtag(int pin, string state)
    {
        // PUOV decides whatever DDFn, PORTFn and PUD say; the driver is off; PINFn reads 0 whatever the level
        Check('F', pin, "0x30=FF 0x31=FF", 1, state, 0, Jtag());
        Check('F', pin, "0x30=00 0x31=00", 1, state, 0, Jtag());
        Check('F', pin, "0x30=00 0x31=FF 0x55=10", 1, state, 0, Jtag());
    }

    // ── Port G, Tables 13-22 and 13-23 ─────────────────────────────────────────────────────────────────
    [Test(Description = "Table 13-22 PG4 (TOSC1): PUOE AS2, PUOV 0; DDOE AS2, DDOV 0; PVOE 0; DIEOE AS2, DIEOV EXCLK (0 with the crystal)")]
    public void PortG4_As2()
    {
        Check('G', 4, "0x33=10 0x34=10 0xB6=20", 1, "Input", 0);
        Check('G', 4, "0x33=00 0x34=10 0xB6=20", 1, "Input", 0);
        Check('G', 4, "0x33=10 0x34=10 0xB6=00", -1, "High", 1);
    }

    [Test(Description = "Table 13-22 PG4 with AS2 and EXCLK: PUOE = DDOE = AS2 with PUOV = DDOV = 0, DIEOE = AS2 with DIEOV = EXCLK: the driver and the pull-up are off and the digital input reads the pin (13.3.7's \"disconnected from the port\" words the crystal case)")]
    public void PortG4_As2Exclk_ReadsThePin()
    {
        Check('G', 4, "0x33=00 0x34=10 0xB6=40 0xB6=60", 1, "Input", 1);
    }

    [Test(Description = "Table 13-23 PG3 (TOSC2): PUOE = DDOE = DIEOE = AS2 • !EXCLK, PUOV = DDOV = DIEOV = 0, PVOE 0")]
    public void PortG3_As2()
    {
        Check('G', 3, "0x33=08 0x34=08 0xB6=20", 1, "Input", 0);
        Check('G', 3, "0x33=00 0x34=08 0xB6=20", 1, "Input", 0);
        // EXCLK: PG3 is a port pin again
        Check('G', 3, "0x33=08 0x34=08 0xB6=40 0xB6=60", -1, "High", 1);
        Check('G', 3, "0x33=00 0x34=08 0xB6=40 0xB6=60", -1, "InputPullup", -1);
        Check('G', 3, "0x33=00 0x34=00 0xB6=40 0xB6=60", 1, "Input", 1);
    }

    [TestCase(2, "Low", Description = "Table 13-23 PG2 (ALE): PUOE = DDOE = PVOE = SRE, PUOV 0, DDOV 1, PVOV ALE (low between accesses)")]
    [TestCase(1, "High", Description = "Table 13-23 PG1 (RD): PUOE = DDOE = PVOE = SRE, PUOV 0, DDOV 1, PVOV RD (high between accesses)")]
    [TestCase(0, "High", Description = "Table 13-23 PG0 (WR): PUOE = DDOE = PVOE = SRE, PUOV 0, DDOV 1, PVOV WR (high between accesses)")]
    public void PortG2To0_Sre(int pin, string state)
    {
        var inverse = state == "High" ? "00" : $"{1 << pin:X2}";
        // DIEOE 0: PINGn reads the strobe driven
        Check('G', pin, $"0x33=00 0x34={inverse} 0x74=80", -1, state, state == "High" ? 1 : 0);
        Check('G', pin, $"0x33=00 0x34={inverse} 0x74=80 0x74=00", -1, inverse == "00" ? "Input" : "InputPullup", -1);
    }

    // ── PTOE: '-' in Tables 13-22 to 13-35: a PINx write toggles PORTxn on every pin ───────────────────
    [TestCase('G', 5)]
    [TestCase('G', 4)]
    [TestCase('G', 3)]
    [TestCase('G', 0)]
    [TestCase('H', 7)]
    [TestCase('H', 0)]
    [TestCase('J', 7)]
    [TestCase('J', 0)]
    [TestCase('K', 7)]
    [TestCase('K', 0)]
    [TestCase('L', 7)]
    [TestCase('L', 0)]
    public void PinWriteTogglesPort(char port, int pin)
    {
        var m = new ArduinoMegaSimulation();
        Write(m, $"0x{PinAddr(port):X}={1 << pin:X2}");
        Assert.That(m.Cpu.ReadData((ushort)(PinAddr(port) + 2)), Is.EqualTo(1 << pin));
        Write(m, $"0x{PinAddr(port):X}={1 << pin:X2}");
        Assert.That(m.Cpu.ReadData((ushort)(PinAddr(port) + 2)), Is.Zero);
    }

    // ── 13.1, 13.4: the three registers of every port ─────────────────────────────────────────────────
    [TestCase('A')] [TestCase('B')] [TestCase('C')] [TestCase('D')] [TestCase('E')] [TestCase('F')]
    [TestCase('G')] [TestCase('H')] [TestCase('J')] [TestCase('K')] [TestCase('L')]
    public void ThreeRegistersPerPort(char port)
    {
        var m = new ArduinoMegaSimulation();
        var pin = (ushort)PinAddr(port);
        var mask = port == 'G' ? 0x3F : 0xFF;
        // 13.4: PORTx and DDRx reset to 0
        Assert.That(m.Cpu.ReadData((ushort)(pin + 1)), Is.Zero, "DDR initial");
        Assert.That(m.Cpu.ReadData((ushort)(pin + 2)), Is.Zero, "PORT initial");
        // DDRx and PORTx read back what is written; PINx is the pin, a write to it stores nothing
        Write(m, $"0x{pin + 1:X}=0F 0x{pin + 2:X}=05");
        Assert.That(m.Cpu.ReadData((ushort)(pin + 1)), Is.EqualTo(0x0F & mask));
        Assert.That(m.Cpu.ReadData((ushort)(pin + 2)), Is.EqualTo(0x05 & mask));
        Assert.That(m.Cpu.ReadData(pin), Is.EqualTo(0x05 & mask), "PINx reads the outputs");
        Assert.That(Port(m, port).GetPinState(0), Is.EqualTo(PinState.High));
        Assert.That(Port(m, port).GetPinState(1), Is.EqualTo(PinState.Low));
        Assert.That(Port(m, port).GetPinState(4), Is.EqualTo(PinState.Input));
        // PUD in MCUCR: "the I/O ports pull-up resistors are disabled", every port
        Write(m, $"0x{pin + 2:X}=F5");
        Assert.That(Port(m, port).GetPinState(4), Is.EqualTo(PinState.InputPullup));
        Write(m, "0x55=10");
        Assert.That(Port(m, port).GetPinState(4), Is.EqualTo(PinState.Input));
        Assert.That(Port(m, port).GetPinState(0), Is.EqualTo(PinState.High), "PUD leaves an output");
    }

    [Test(Description = "13.1: \"Enabling the alternate function of some of the port pins does not affect the use of the other pins in the port as general digital I/O\" (TXEN1 takes PD3 only)")]
    public void AlternateFunctionTakesItsPinOnly()
    {
        var m = Check('D', 3, "0x2A=F0 0x2B=A0 0xC9=08", -1, "High", -1);
        Assert.That(m.PortD.GetPinState(7), Is.EqualTo(PinState.High));
        Assert.That(m.PortD.GetPinState(6), Is.EqualTo(PinState.Low));
        Assert.That(m.PortD.GetPinState(2), Is.EqualTo(PinState.Input));
    }

    [Test(Description = "13.2.3: \"When switching between tri-state ({DDxn, PORTxn} = 0b00) and output high ({DDxn, PORTxn} = 0b11), an intermediate state with either pull-up enabled {DDxn, PORTxn} = 0b01) or output low ({DDxn, PORTxn} = 0b10) must occur\"")]
    public void IntermediateStates()
    {
        var m = Check('L', 0, "0x10B=01", -1, "InputPullup", -1);
        Check('L', 0, "0x10A=01", -1, "High", -1, m);
        m = Check('L', 1, "0x10A=02", -1, "Low", -1);
        Check('L', 1, "0x10B=02", -1, "High", -1, m);
    }

    [Test(Description = "Table 13-20 gives PF3:0 DIEOE 0; DIDR0 (ADC chapter, a register's description) disables the digital input: PINF0 reads 0")]
    public void Didr0DisablesPf0()
    {
        Check('F', 0, "0x7E=01", 1, "Input", 0);
        Check('F', 1, "0x7E=01", 1, "Input", 1);
    }
}
