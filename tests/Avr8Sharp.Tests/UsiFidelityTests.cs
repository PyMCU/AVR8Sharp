using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The USI against the ATtiny25/45/85 datasheet (chapter "USI - Universal Serial Interface" and
/// table 10-5 of the port B alternate functions), on the ATtiny85 layout.
/// </summary>
[TestFixture]
public class UsiFidelity : AvrTestBase
{
    const int USICR = 0x2d;
    const int USISR = 0x2e;
    const int USIDR = 0x2f;
    const int USIBR = 0x30;
    const int PINB = 0x36;
    const int DDRB = 0x37;
    const int PORTB = 0x38;

    const int USICNT_MASK = 0x0f;
    const int USIDC = 1 << 4;
    const int USIPF = 1 << 5;
    const int USIOIF = 1 << 6;
    const int USISIF = 1 << 7;

    const int USITC = 1 << 0;
    const int USICLK = 1 << 1;
    const int USICS0 = 1 << 2;
    const int USICS1 = 1 << 3;
    const int USIWM0 = 1 << 4;
    const int USIWM1 = 1 << 5;
    const int USIOIE = 1 << 6;
    const int USISIE = 1 << 7;

    const byte DI = 0;  // DI/SDA
    const byte DO = 1;
    const byte USCK = 2; // USCK/SCL

    // ATmega328P Timer0 registers, clear of the ATtiny85 USI and port B addresses used here
    const int TIFR0 = 0x35;
    const int TCCR0A = 0x44;
    const int TCCR0B = 0x45;
    const int OCR0A = 0x47;
    const int OCF0A = 1 << 1;

    private GpioPort _portB = null!;
    private UsiPeripheral _usi = null!;

    protected override void SetupPeripherals()
    {
        _portB = new GpioPort(Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
        _usi = new UsiPeripheral(Cpu, UsiPeripheral.Attiny85UsiConfig);
    }

    // The level at the pin. An instruction reads it through PINx a cycle later: "a single signal transition on the
    // pin will be delayed between ½ and 1½ system clock period depending upon the time of assertion"
    private bool PinHigh(byte pin) => (Cpu.Mmio.Data[PINB] & (1 << pin)) != 0;

    private void RunTo(ulong cycle)
    {
        while (Cpu.Cycles < cycle)
        {
            Cpu.Cycles++;
            Cpu.Tick();
        }
    }

    [Test(Description = "Three-wire mode: DO (PB1) shows USIDR bit 7, PORTB and DDRB keep their values and DI is left alone")]
    public void ThreeWireDrivesDoAndKeepsPortRegister()
    {
        Cpu.WriteData(DDRB, (1 << DO) | (1 << USCK) | (1 << DI));
        Cpu.WriteData(PORTB, 1 << DI);
        Cpu.WriteData(USICR, USIWM0);
        Cpu.WriteData(USIDR, 0x80);
        Assert.Multiple(() =>
        {
            Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.High), "DO follows USIDR bit 7");
            Assert.That(_portB.GetPinState(DI), Is.EqualTo(PinState.High), "DI keeps its PORTB value");
            Assert.That(Cpu.ReadData(PORTB), Is.EqualTo(1 << DI));
            Assert.That(Cpu.ReadData(DDRB), Is.EqualTo((1 << DO) | (1 << USCK) | (1 << DI)));
        });

        Cpu.WriteData(USIDR, 0x7f);
        Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.Low));
        Cpu.WriteData(USICR, 0);
        Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.Low), "with the USI off DO is PORTB1 again");
    }

    [Test(Description = "Two-wire mode: SDA is pulled low by USIDR bit 7 or by PORTB0, and released otherwise")]
    public void TwoWireSdaIsOpenDrain()
    {
        Cpu.WriteData(DDRB, (1 << DI) | (1 << USCK));
        Cpu.WriteData(PORTB, (1 << DI) | (1 << USCK));
        Cpu.WriteData(USICR, USIWM1);
        Assert.That(_portB.GetPinState(DI), Is.EqualTo(PinState.Low), "USIDR is 0 after reset");

        Cpu.WriteData(USIDR, 0x80);
        Assert.That(_portB.GetPinState(DI), Is.Not.EqualTo(PinState.Low).And.Not.EqualTo(PinState.High), "released, not driven high");
        Assert.That(PinHigh(DI), Is.True);

        Cpu.WriteData(PORTB, 1 << USCK);
        Assert.That(_portB.GetPinState(DI), Is.EqualTo(PinState.Low), "a zero in PORTB0 pulls SDA low");
        Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.Input), "DO is not used in two-wire mode");
    }

    [Test(Description = "Software strobe: the shift shows the new bit 7 on DO in the same write, DI sampled the cycle before the strobe")]
    public void SoftwareStrobeChangesOutputImmediately()
    {
        Cpu.WriteData(DDRB, 1 << DO);
        Cpu.WriteData(USICR, USIWM0);
        Cpu.WriteData(USIDR, 0x40);
        Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.Low));
        _portB.SetPinValue(DI, true);
        // "The value shifted into the USI Data Register is sampled the previous instruction cycle"
        RunTo(Cpu.Cycles + 1);
        Cpu.WriteData(USICR, USIWM0 | USICLK);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(USIDR), Is.EqualTo(0x81));
            Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.High));
            Assert.That(Cpu.ReadData(USISR) & USICNT_MASK, Is.EqualTo(1));
            Assert.That(Cpu.ReadData(USICR), Is.EqualTo(USIWM0), "USICLK reads as zero");
        });
    }

    [Test(Description = "External clock, positive edge: sample on the rising edge, the latch holds DO until the falling edge, both edges count")]
    public void ExternalClockLatchesOutputUntilOppositeEdge()
    {
        Cpu.WriteData(DDRB, 1 << DO);
        _portB.SetPinValue(USCK, false);
        _portB.SetPinValue(DI, false);
        Cpu.WriteData(USICR, USIWM0 | USICS1);
        Cpu.WriteData(USIDR, 0x80);
        Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.High), "the latch is open while USCK is low");

        _portB.SetPinValue(USCK, true);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(USIDR), Is.EqualTo(0x00), "shifted on the rising edge");
            Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.High), "the latch holds the old bit 7");
            Assert.That(Cpu.ReadData(USISR) & USICNT_MASK, Is.EqualTo(1));
        });

        Cpu.WriteData(USIDR, 0x00);
        Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.High), "a write while the latch is closed waits");

        _portB.SetPinValue(USCK, false);
        Assert.Multiple(() =>
        {
            Assert.That(_portB.GetPinState(DO), Is.EqualTo(PinState.Low), "the falling edge opens the latch");
            Assert.That(Cpu.ReadData(USISR) & USICNT_MASK, Is.EqualTo(2), "both edges count");
        });
    }

    [Test(Description = "External clock, negative edge (USICS0 = 1): the shift register samples on the falling edge")]
    public void ExternalClockNegativeEdge()
    {
        _portB.SetPinValue(USCK, false);
        _portB.SetPinValue(DI, true);
        Cpu.WriteData(USICR, USICS1 | USICS0);
        _portB.SetPinValue(USCK, true);
        Assert.That(Cpu.ReadData(USIDR), Is.Zero);
        _portB.SetPinValue(USCK, false);
        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(USIDR), Is.EqualTo(0x01));
            Assert.That(Cpu.ReadData(USISR) & USICNT_MASK, Is.EqualTo(2), "the clock input works with no wire mode selected");
        });
    }

    [Test(Description = "USITC toggles the PORTB2 value; with USICS1 and USICLK it clocks the counter, not the pin edges")]
    public void UsitcTogglesPortAndStrobesCounter()
    {
        Cpu.WriteData(USICR, USIWM0 | USICS1 | USICLK | USITC);
        Assert.That(Cpu.ReadData(PORTB), Is.EqualTo(1 << USCK), "USITC toggles the PORT value even with DDRB2 = 0");

        _portB.SetPinValue(USCK, false); // the outside holds USCK: the toggles make no edge
        for (var i = 0; i < 15; i++)
        {
            Cpu.WriteData(USICR, USIWM0 | USICS1 | USICLK | USITC);
        }

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(USISR) & USIOIF, Is.EqualTo(USIOIF), "16 strobes overflow the counter");
            Assert.That(Cpu.ReadData(PORTB), Is.Zero, "16 toggles");
            Assert.That(Cpu.ReadData(USIDR), Is.Zero, "no edge reached the shift register");
        });
    }

    [Test(Description = "USICLK reads as zero but stays the counter clock select: an SBI of USITC still clocks the counter")]
    public void UsiclkSelectSurvivesBitWrites()
    {
        _portB.SetPinValue(USCK, false);
        Cpu.WriteData(USICR, USIWM0 | USICS1 | USICLK);
        Assert.That(Cpu.ReadData(USICR), Is.EqualTo(USIWM0 | USICS1));
        Cpu.WriteData(USICR, USITC, USITC); // sbi USICR, USITC
        Assert.That(Cpu.ReadData(USISR) & USICNT_MASK, Is.EqualTo(1));
        Cpu.WriteData(USICR, USIWM0 | USICS1);
        _portB.SetPinValue(USCK, true);
        Assert.That(Cpu.ReadData(USISR) & USICNT_MASK, Is.EqualTo(2), "with USICLK = 0 the pin edges count");
    }

    [Test(Description = "USICS = 01: each Timer/Counter0 compare match shifts and counts")]
    public void Timer0CompareMatchClocksTheUsi()
    {
        var timer0 = new TimerPeripheral(Cpu, TimerPeripheral.Timer0Config);
        var usi = new UsiPeripheral(Cpu, new UsiConfig(0x2d + 0x60, 0x2e + 0x60, 0x2f + 0x60, 0x30 + 0x60, 0x0d, 0x0e,
            port: PORTB, dataInputPin: DI, dataOutputPin: DO, clockPin: USCK), timer0);
        Cpu.WriteData(0x2f + 0x60, 0x01);
        Cpu.WriteData(0x2d + 0x60, USICS0);
        Cpu.WriteData(OCR0A, 9);
        Cpu.WriteData(TCCR0A, 2); // CTC
        Cpu.WriteData(TCCR0B, 1);
        for (var i = 1; i <= 16; i++)
        {
            RunTo((ulong)(10 * i + 1));
            Cpu.WriteData(TIFR0, OCF0A);
        }

        Assert.Multiple(() =>
        {
            Assert.That(Cpu.ReadData(0x2e + 0x60) & USIOIF, Is.EqualTo(USIOIF), "16 compare matches");
            Assert.That(Cpu.ReadData(0x2f + 0x60), Is.Zero, "shifted out");
        });
        GC.KeepAlive(usi);
    }

    [Test(Description = "Two-wire start condition driven by the outside on the pins sets USISIF, the stop sets USIPF")]
    public void StartAndStopFromOutsidePins()
    {
        Cpu.WriteData(USICR, USIWM1 | USISIE);
        _portB.SetPinValue(DI, true);
        _portB.SetPinValue(USCK, true);
        _portB.SetPinValue(DI, false);
        Assert.That(Cpu.ReadData(USISR) & USISIF, Is.EqualTo(USISIF));
        _portB.SetPinValue(USCK, false);
        _portB.SetPinValue(DI, true);
        Assert.That(Cpu.ReadData(USISR) & USIPF, Is.Zero, "SDA rising while SCL is low is data");
        _portB.SetPinValue(DI, false);
        _portB.SetPinValue(USCK, true);
        _portB.SetPinValue(DI, true);
        Assert.That(Cpu.ReadData(USISR) & USIPF, Is.EqualTo(USIPF));

        Cpu.WriteData(USISR, USIPF);
        Assert.That(Cpu.ReadData(USISR) & USIPF, Is.Zero, "USIPF is cleared by writing a one");
    }

    [TestCase(USIWM0, Description = "Three-wire mode: any USCK edge sets USISIF")]
    [TestCase(0, Description = "Output disable mode: any USCK edge sets USISIF")]
    public void UsckEdgeSetsUsisifOutsideTwoWireMode(int mode)
    {
        Cpu.WriteData(USICR, (byte)mode);
        _portB.SetPinValue(USCK, true);
        Assert.That(Cpu.ReadData(USISR) & USISIF, Is.EqualTo(USISIF));
    }

    [Test(Description = "After a start condition SCL is held low from its falling edge until USISIF is cleared")]
    public void StartConditionHoldsScl()
    {
        Cpu.WriteData(USIDR, 0xff);
        Cpu.WriteData(DDRB, 1 << USCK);
        Cpu.WriteData(PORTB, 1 << USCK);
        Cpu.WriteData(USICR, USIWM1 | USICS1);
        _portB.SetPinValue(DI, true);
        _portB.SetPinValue(DI, false);
        Assert.That(PinHigh(USCK), Is.True, "no hold before SCL falls");

        Cpu.WriteData(PORTB, 0);
        Cpu.WriteData(PORTB, 1 << USCK);
        Assert.That(_portB.GetPinState(USCK), Is.EqualTo(PinState.Low), "held after the falling edge");

        Cpu.WriteData(USISR, USISIF);
        Assert.That(_portB.GetPinState(USCK), Is.Not.EqualTo(PinState.Low), "clearing USISIF releases SCL");
    }

    [TestCase(USIWM1 | USIWM0, true, Description = "USIWM = 11: SCL is held low after a counter overflow until USIOIF is cleared")]
    [TestCase(USIWM1, false, Description = "USIWM = 10: no hold on overflow")]
    public void OverflowHoldsSclOnlyInMode11(int mode, bool held)
    {
        Cpu.WriteData(USIDR, 0xff);
        Cpu.WriteData(DDRB, 1 << USCK);
        Cpu.WriteData(PORTB, 1 << USCK);
        Cpu.WriteData(USICR, (byte)(mode | USICS1));
        Cpu.WriteData(USISR, 0xfe); // clears the flags the earlier USCK edges set, counter at 14
        Cpu.WriteData(PORTB, 0);
        Cpu.WriteData(PORTB, 1 << USCK);
        Assert.That(Cpu.ReadData(USISR) & USIOIF, Is.EqualTo(USIOIF));
        Assert.That(_portB.GetPinState(USCK) == PinState.Low, Is.EqualTo(held));

        Cpu.WriteData(USISR, USIOIF);
        Assert.That(_portB.GetPinState(USCK), Is.Not.EqualTo(PinState.Low));
    }

    [Test(Description = "Taking the start or overflow vector leaves the flag set: only writing a one clears it")]
    public void VectorsDoNotClearTheFlags()
    {
        Cpu.WriteData(USICR, USIWM1 | USISIE | USIOIE);
        _portB.SetPinValue(USCK, true);
        _portB.SetPinValue(DI, true);
        _portB.SetPinValue(DI, false);
        Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
        Cpu.Tick();
        Assert.That(Cpu.Pc, Is.EqualTo(0x0d), "USI_START is vector 13");
        Assert.That(Cpu.ReadData(USISR) & USISIF, Is.EqualTo(USISIF), "still set after the vector");

        Cpu.WriteData(USISR, 0x0f);
        Assert.That(Cpu.ReadData(USISR) & USISIF, Is.EqualTo(USISIF), "writing a zero does not clear it");
        Cpu.WriteData(USISR, USISIF | 0x0f);
        Assert.That(Cpu.ReadData(USISR) & USISIF, Is.Zero);

        Cpu.Mmio.Data[SREG] = 0x80;
        Cpu.WriteData(USICR, USIWM1 | USIOIE | USICLK);
        Assert.That(Cpu.ReadData(USISR) & USIOIF, Is.EqualTo(USIOIF), "the strobe overflowed the counter");
        Cpu.Tick();
        Assert.That(Cpu.Pc, Is.EqualTo(0x0e), "USI_OVF is vector 14");
        Assert.That(Cpu.ReadData(USISR) & USIOIF, Is.EqualTo(USIOIF));
    }

    [Test(Description = "USIBR is read only and takes USIDR when the counter overflows")]
    public void UsibrIsReadOnly()
    {
        Cpu.WriteData(USIBR, 0x55);
        Assert.That(Cpu.ReadData(USIBR), Is.Zero);
        Cpu.WriteData(USIDR, 0x40);
        Cpu.WriteData(USISR, 0x0f);
        Cpu.WriteData(USICR, USICLK);
        Assert.That(Cpu.ReadData(USIBR), Is.EqualTo(0x80));
    }

    [Test(Description = "USIDC reads one when USIDR bit 7 differs from the SDA pin, and is read only")]
    public void UsidcComparesBit7WithThePin()
    {
        Cpu.WriteData(USICR, USIWM1);
        Cpu.WriteData(USIDR, 0x80);
        _portB.SetPinValue(DI, false);
        Assert.That(Cpu.ReadData(USISR) & USIDC, Is.EqualTo(USIDC));
        _portB.SetPinValue(DI, true);
        Assert.That(Cpu.ReadData(USISR) & USIDC, Is.Zero);
        Cpu.WriteData(USISR, USIDC);
        Assert.That(Cpu.ReadData(USISR), Is.Zero);
    }

    [Test(Description = "A USCK edge and a software strobe do not allocate")]
    public void ClockingDoesNotAllocate()
    {
        Cpu.WriteData(DDRB, 1 << DO);
        Cpu.WriteData(USICR, USIWM0 | USICS1);
        var level = false;
        Allocations.AssertNoAllocations(() => {
            level = !level;
            _portB.SetPinValue(USCK, level);
        });

        Cpu.WriteData(USICR, USIWM1);
        Allocations.AssertNoAllocations(() => Cpu.WriteData(USICR, USIWM1 | USICLK));
    }
}

/// <summary>The ATtiny24/44/84 USI: port A pins and vectors 15 and 16.</summary>
[TestFixture]
public class UsiAttinyX4 : AvrTestBase
{
    const int USICR = 0x2d;
    const int USIDR = 0x2f;
    const int PINA = 0x39;
    const int DDRA = 0x3a;
    const int PORTA = 0x3b;

    private GpioPort _portA = null!;

    protected override void SetupPeripherals()
    {
        _portA = new GpioPort(Cpu, new GpioPortConfig(pin: PINA, ddr: DDRA, port: PORTA));
        _ = new UsiPeripheral(Cpu, UsiPeripheral.AttinyX4UsiConfig);
    }

    [Test(Description = "DO is PA5 in three-wire mode")]
    public void DoIsPa5()
    {
        Cpu.WriteData(DDRA, 1 << 5);
        Cpu.WriteData(USICR, 1 << 4);
        Cpu.WriteData(USIDR, 0x80);
        Assert.That(_portA.GetPinState(5), Is.EqualTo(PinState.High));
    }

    [Test(Description = "A start condition on PA6 (SDA) with PA4 (SCL) high takes USI_STR, vector 15")]
    public void StartVectorIs15()
    {
        Cpu.WriteData(USICR, (1 << 7) | (1 << 5));
        _portA.SetPinValue(4, true);
        _portA.SetPinValue(6, true);
        _portA.SetPinValue(6, false);
        Cpu.Mmio.Data[SREG] = 0x80;
        Cpu.Tick();
        Assert.That(Cpu.Pc, Is.EqualTo(0x0f));
    }
}

/// <summary>
/// ATtiny85 firmware built with avr-gcc 8.5 from ATTinyCore 1.5.2 (its SPI library and its Wire
/// library on USI_TWI_Master and USI_TWI_Slave, core included), with the other side of the bus
/// played from the host through the pins.
/// </summary>
[TestFixture]
public class UsiFirmware
{
    const int PINB = 0x36;
    const int DDRB = 0x37;
    const int PORTB = 0x38;
    const byte SDA = 0;
    const byte DO = 1;
    const byte SCL = 2;

    private AVR8Sharp.Core.Utils.AvrRunner _runner = null!;
    private GpioPort _portB = null!;

    private AVR8Sharp.Core.Cpu Cpu => _runner.Cpu;

    private void Boot(string hex)
    {
        _runner = new AVR8Sharp.Core.Utils.AvrRunner(new byte[0x2000], 512);
        _runner.Cpu.RamStart = 0x60;
        _portB = new GpioPort(_runner.Cpu, new GpioPortConfig(pin: PINB, ddr: DDRB, port: PORTB));
        _ = new UsiPeripheral(_runner.Cpu, UsiPeripheral.Attiny85UsiConfig);
        _runner.LoadHex(hex);
    }

    private void RunUntil(Func<bool> condition, long maxCycles = 2_000_000)
    {
        for (long run = 0; !condition(); run += 100)
        {
            Assert.That(run, Is.LessThan(maxCycles), "timed out");
            _runner.RunCycles(100);
        }
    }

    private bool Bus(byte pin) => (Cpu.Mmio.Data[PINB] & (1 << pin)) != 0;

    // SPI.begin (); then transfer (0xA5) and (0x3C) with the default settings (USITC loop, external
    // clock), (0x81) and (0x7E) at 4 MHz (USICLK software strobe), (0xC3) and (0x18) at 2 MHz (SBI USITC).
    // The replies go to result[6] at 0xB8, done at 0xB7.
    const string SpiMasterHex =
        ":100000001BC0C6C23EC05EC23CC047C33AC0F9C1B5\n" +
        ":1000100038C037C036C035C034C033C032C0010329\n" +
        ":100020000000040001020408102002020202020281\n" +
        ":100030000000000038002A0211241FBECFE5D2E0E4\n" +
        ":10004000DEBFCDBF10E0A0E6B0E0ECE1F8E002C01A\n" +
        ":1000500005900D92A237B107D9F720E0A2E7B0E0F2\n" +
        ":1000600001C01D92A73CB207E1F710E0CCE1D0E05F\n" +
        ":1000700003C02197FE01CAD3CB31D107D1F7B5D246\n" +
        ":10008000CBC3BECFCF92DF92EF92FF920F931F931D\n" +
        ":10009000CF93DF936C017B01E40EF51E10E000E0CE\n" +
        ":1000A0006E157F0571F0EB01D601ED91FC91019089\n" +
        ":1000B000F081E02D6991C6010995080F191FBE0155\n" +
        ":1000C000EFCFC801DF91CF911F910F91FF90EF907B\n" +
        ":1000D000DF90CF900895082E000C8795000C87952F\n" +
        ":1000E000000C8795000C8795000C8795000C879570\n" +
        ":1000F000000C8795000C879508959DB120E42EB9DA\n" +
        ":100100008FB981E123E192FD13C08DB92DB98DB96D\n" +
        ":100110002DB98DB92DB98DB92DB98DB92DB98DB92F\n" +
        ":100120002DB98DB92DB98DB92DB98FB19DB908955E\n" +
        ":100130008DB98DB98DB92DB98DB92DB98DB92DB9AF\n" +
        ":100140008DB92DB98DB92DB98DB92DB98DB92DB9FF\n" +
        ":10015000ECCF90E49EB98FB9689A689A689A689AC9\n" +
        ":10016000689A689A689A689A689A689A689A689A7F\n" +
        ":10017000689A689A689A689A8FB108959DB191605B\n" +
        ":1001800020E42EB98FB980E19DB9262F2A95F1F789\n" +
        ":100190008150D1F78FB108951F93CF93DF93C09112\n" +
        ":1001A0007600D091770010917500909160009923AE\n" +
        ":1001B00031F0612FFE01DF91CF911F9109948BDF08\n" +
        ":1001C000612FFE010995DF91CF911F9184CFCF93CD\n" +
        ":1001D000DF9300D000D000D0CDB7DEB749835A837B\n" +
        ":1001E0007C838D839E836DB98981809360008C812F\n" +
        ":1001F000809375008D819E81909377008093760027\n" +
        ":100200008A8161E0811101C060E082E026960FB62C\n" +
        ":10021000F894DEBF0FBECDBFDF91CF91AAC2CF93BE\n" +
        ":10022000DF9300D000D000D0CDB7DEB78DB18F7195\n" +
        ":100230008DB98DB18A618DB9BA9AB99AB8988EEB99\n" +
        ":1002400090E09E838D8341E050E06AE171E09E8101\n" +
        ":1002500026960FB6F894DEBF0FBECDBFDF91CF91CB\n" +
        ":10026000B6CFCF93DF9300D000D000D0CDB7DEB7AC\n" +
        ":1002700049835A836B837C838D839E838091740032\n" +
        ":10028000882381F09FB7F894809174008130C9F47D\n" +
        ":100290008BB7809372002BB7809173008095822377\n" +
        ":1002A0008BBF9FBF49815A816B817C818D819E81EB\n" +
        ":1002B00026960FB6F894DEBF0FBECDBFDF91CF916B\n" +
        ":1002C00086CF90937200EECF80917400882361F006\n" +
        ":1002D0009FB7F8942091740080917200213019F436\n" +
        ":1002E0008BBF9FBF08958FBF0895DC011F96ED91CE\n" +
        ":1002F000FC9180A191A122A133A1821B930B8F714C\n" +
        ":1003000099270895DC011F96ED91FC9120A131A160\n" +
        ":1003100082A193A12817390739F082A193A1E80F90\n" +
        ":10032000F91F808190E008958FEF9FEF0895DC0121\n" +
        ":100330001F96ED91FC9120A131A182A193A12817D4\n" +
        ":10034000390779F0A2A1B3A1AE0FBF1F8C9122A1F2\n" +
        ":1003500033A12F5F3F4F2F71332733A322A390E0A8\n" +
        ":1003600008958FEF9FEF08952FB7F894FC0145850E\n" +
        ":1003700056853AE06095089420F478B3752378BBED\n" +
        ":1003800004C078B3742B78BB000021D020D01FD0DC\n" +
        ":100390001ED066953A9581F72FBF81E090E00895D1\n" +
        ":1003A00008954091840020E038E011D010D00FD0A3\n" +
        ":1003B0000ED00DD0889476B3742309F00894279555\n" +
        ":1003C0003A9509F0F3CF03D002D0822F089580919F\n" +
        ":1003D0008900982F9A95F1F70895FB0120A131A18A\n" +
        ":1003E0002F5F3F4F2F71332742A153A1421753076D\n" +
        ":1003F00039F0A0A1B1A1A60FB71F8C9331A320A300\n" +
        ":1004000008951F920F920FB60F9211242F933F93CE\n" +
        ":100410004F935F936F937F938F939F93AF93BF930C\n" +
        ":10042000EF93FF93BEDF6091870070918800D5DF66\n" +
        ":10043000449AFF91EF91BF91AF919F918F917F91DE\n" +
        ":100440006F915F914F913F912F910F900FBE0F9041\n" +
        ":100450001F901895E8E7F0E01382128288EE93E08F\n" +
        ":10046000A0E0B0E084839583A683B78386E690E01E\n" +
        ":10047000918380838AE890E0908B878782E08487ED\n" +
        ":1004800081E085878EEF8687118A089590916100BB\n" +
        ":100490009F3FB9F0981711F08F3F99F489B78B7986\n" +
        ":1004A00089BF43D1E091AF00F091B000309731F0B7\n" +
        ":1004B0008091AE0090818095892380838FEF809317\n" +
        ":1004C000610008951F920F920FB60F9211242F937F\n" +
        ":1004D0003F934F935F936F937F938F939F93AF93CC\n" +
        ":1004E000BF93EF93FF938091B1009091B200A091E0\n" +
        ":1004F000B300B091B400892B8A2B8B2B61F18091D2\n" +
        ":10050000B1009091B200A091B300B091B400181660\n" +
        ":1005100019061A061B0694F58091B1009091B2005D\n" +
        ":10052000A091B300B091B4000197A109B1098093E3\n" +
        ":10053000B1009093B200A093B300B093B400809147\n" +
        ":10054000B1009091B200A091B300B091B400892B9A\n" +
        ":100550008A2B8B2B99F48FEF99DFFF91EF91BF914D\n" +
        ":10056000AF919F918F917F916F915F914F913F914B\n" +
        ":100570002F910F900FBE0F901F9018959091AE0085\n" +
        ":10058000E091AF00F091B000808189278083E5CFB2\n" +
        ":100590001F920F920FB60F9211242F933F934F93F8\n" +
        ":1005A0005F936F937F938F939F93AF93BF93EF93DB\n" +
        ":1005B000FF938091B5009091B600892B29F0E091CE\n" +
        ":1005C000B500F091B6000995FF91EF91BF91AF9101\n" +
        ":1005D0009F918F917F916F915F914F913F912F915B\n" +
        ":1005E0000F900FBE0F901F901895B3D002D054D02B\n" +
        ":1005F000FECF0F931F93CF93DF9300D000D000D096\n" +
        ":10060000CDB7DEB70CDE8EEB90E09E838D8341E0AC\n" +
        ":1006100050E06AE171E09E8124DE85EABDDD08EBF1\n" +
        ":1006200010E0F80180838CE3B7DDF80181834CDEB4\n" +
        ":100630008DE790E09E838D8341E050E06AE170E0B9\n" +
        ":100640009E810FDE81E8A8DDF80182838EE7A4DDBC\n" +
        ":10065000F801838339DE89EA90E09E838D8341E04F\n" +
        ":1006600050E06AE170E09E81FCDD83EC95DDF801ED\n" +
        ":10067000848388E191DDF801858326DE81E0809323\n" +
        ":10068000B70026960FB6F894DEBF0FBECDBFDF9140\n" +
        ":10069000CF911F910F91089508951F921FB61F9239\n" +
        ":1006A00011242F933F938F939F93AF93BF93809188\n" +
        ":1006B000BF009091C000A091C100B091C2003091E4\n" +
        ":1006C000BE0026E0230F2D3760F129E8230F0396A3\n" +
        ":1006D000A11DB11D2093BE008093BF009093C00068\n" +
        ":1006E000A093C100B093C2008091C3009091C40058\n" +
        ":1006F000A091C500B091C6000196A11DB11D8093C7\n" +
        ":10070000C3009093C400A093C500B093C600BF91EE\n" +
        ":10071000AF919F918F913F912F911F901FBE1F907E\n" +
        ":1007200018950296A11DB11DD5CF10BE8CB581784C\n" +
        ":100730008CBD1FBC1EBC1BBC1DBC89B78B7989BF7F\n" +
        ":1007400084E688BF80E48CBD8FEF8DBD87EC80BFD1\n" +
        ":10075000089583E08ABD83BF789489B7826089BF9A\n" +
        ":1007600080E48CBD8FEF8DBD87EC80BF86E886B9B5\n" +
        ":10077000089587FF09C08F7771F1813071F1823060\n" +
        ":1007800071F1833009F08FEF90E0FC01E25EFF4FE2\n" +
        ":100790003491FC01EC5DFF4F2491FC01E65DFF4FBD\n" +
        ":1007A000E491EE23B9F0332329F03130D1F48AB546\n" +
        ":1007B0008F778ABDF0E0EE0FFF1FE05DFF4FA59140\n" +
        ":1007C000B4918FB761111EC0F894EC9120952E233F\n" +
        ":1007D0002C938FBF089585E0D7CF82E0D5CF84E0FA\n" +
        ":1007E000D3CF323019F48AB58F7DE3CF333021F483\n" +
        ":1007F00080B78F7D80BFDECF3430E1F68CB58F7D42\n" +
        ":100800008CBDD8CFF894EC912E2BE2CFEE0FFF1FCA\n" +
        ":0C0810000590F491E02D0994F894FFCFBE\n" +
        ":10081C0001FF00000000B401420075019701820144\n" +
        ":02082C00D001F9\n" +
        ":00000001FF\n";

    [Test(Description = "ATTinyCore SPI.transfer in three-wire mode exchanges bytes with a mode 0 slave on DO, DI and USCK")]
    public void SpiMasterTransfers()
    {
        Boot(SpiMasterHex);
        byte[] replies = [0x5a, 0xc6, 0x12, 0x34, 0x9f, 0x01];
        var seen = new List<byte>();
        int index = 0, bit = 0, shift = 0;
        _portB.SetPinValue(SDA, (replies[0] & 0x80) != 0);
        _portB.AddPinInputListener(SCL, high =>
        {
            if (high)
            {
                shift = (shift << 1) | (Bus(DO) ? 1 : 0);
                return;
            }

            if (++bit == 8)
            {
                seen.Add((byte)shift);
                bit = shift = 0;
                index++;
            }

            if (index < replies.Length) _portB.SetPinValue(SDA, ((replies[index] << bit) & 0x80) != 0);
        });

        RunUntil(() => Cpu.Mmio.Data[0xb7] != 0);

        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EqualTo(new byte[] { 0xa5, 0x3c, 0x81, 0x7e, 0xc3, 0x18 }), "bytes the slave received");
            Assert.That(Cpu.Mmio.Data.AsSpan(0xb8, 6).ToArray(), Is.EqualTo(replies), "bytes SPI.transfer returned");
        });
    }

    // Wire.begin (); write 0xA5 0x3C to 0x50 (result[0] = endTransmission ()), requestFrom (0x50, 2)
    // into result[1..3], then write to 0x51, which nobody answers (result[4]). result at 0xC3, done at 0xC2.
    const string TwiMasterHex =
        ":100000000FC0ADC332C048C130C016C52EC0E3C05A\n" +
        ":100010002CC02BC02AC029C028C0A1C2E8C214012C\n" +
        ":1000200011241FBECFE5D2E0DEBFCDBF10E0A0E6B9\n" +
        ":10003000B0E0E0E2FBE002C005900D92A437B1070A\n" +
        ":10004000D9F720E0A4E7B0E001C01D92A33FB207BA\n" +
        ":10005000E1F710E0C0E1D0E003C02197FE0158D5E0\n" +
        ":10006000CF30D107D1F79BD459C5CACFCF92DF92F9\n" +
        ":10007000EF92FF920F931F93CF93DF936C017B015D\n" +
        ":10008000E40EF51E10E000E06E157F0571F0EB0147\n" +
        ":10009000D601ED91FC910190F081E02D6991C601AE\n" +
        ":1000A0000995080F191FBE01EFCFC801DF91CF914D\n" +
        ":1000B0001F910F91FF90EF90DF90CF900895DC019A\n" +
        ":1000C0001F96ED91FC9180A191A122A133A1821BE9\n" +
        ":1000D000930B8F7199270895DC011F96ED91FC9188\n" +
        ":1000E00020A131A182A193A12817390739F082A15B\n" +
        ":1000F00093A1E80FF91F808190E008958FEF9FEFA3\n" +
        ":100100000895DC011F96ED91FC9120A131A182A1FF\n" +
        ":1001100093A12817390779F0A2A1B3A1AE0FBF1F91\n" +
        ":100120008C9122A133A12F5F3F4F2F71332733A32F\n" +
        ":1001300022A390E008958FEF9FEF08952FB7F894D2\n" +
        ":10014000FC01458556853AE06095089420F478B323\n" +
        ":10015000752378BB04C078B3742B78BB000021D022\n" +
        ":1001600020D01FD01ED066953A9581F72FBF81E031\n" +
        ":1001700090E0089508954091800020E038E011D08B\n" +
        ":1001800010D00FD00ED00DD0889476B3742309F020\n" +
        ":10019000089427953A9509F0F3CF03D002D0822F27\n" +
        ":1001A000089580918500982F9A95F1F70895FB01A5\n" +
        ":1001B00020A131A12F5F3F4F2F71332742A153A1BF\n" +
        ":1001C0004217530739F0A0A1B1A1A60FB71F8C9316\n" +
        ":1001D00031A320A308951F920F920FB60F921124FE\n" +
        ":1001E0002F933F934F935F936F937F938F939F933F\n" +
        ":1001F000AF93BF93EF93FF93BEDF60918300709145\n" +
        ":100200008400D5DF449AFF91EF91BF91AF919F9108\n" +
        ":100210008F917F916F915F914F913F912F910F90AF\n" +
        ":100220000FBE0F901F901895E4E7F0E01382128242\n" +
        ":1002300088EE93E0A0E0B0E084839583A683B78343\n" +
        ":1002400087E690E09183808386E890E0908B8787B3\n" +
        ":1002500082E0848781E085878EEF8687118A089502\n" +
        ":10026000909160009F3FB9F0981711F08F3F99F47B\n" +
        ":1002700089B78B7989BF28D4E091AB00F091AC00AD\n" +
        ":10028000309731F08091AA009081809589238083F6\n" +
        ":100290008FEF8093600008951F920F920FB60F9218\n" +
        ":1002A00011242F933F934F935F936F937F938F937B\n" +
        ":1002B0009F93AF93BF93EF93FF938091AD00909185\n" +
        ":1002C000AE00A091AF00B091B000892B8A2B8B2B90\n" +
        ":1002D00061F18091AD009091AE00A091AF00B0911E\n" +
        ":1002E000B000181619061A061B0694F58091AD0089\n" +
        ":1002F0009091AE00A091AF00B091B0000197A1091C\n" +
        ":10030000B1098093AD009093AE00A093AF00B0937D\n" +
        ":10031000B0008091AD009091AE00A091AF00B0917F\n" +
        ":10032000B000892B8A2B8B2B99F48FEF99DFFF91EB\n" +
        ":10033000EF91BF91AF919F918F917F916F915F915D\n" +
        ":100340004F913F912F910F900FBE0F901F901895D6\n" +
        ":100350009091AA00E091AB00F091AC0080818927D8\n" +
        ":100360008083E5CFC09AC29ABA9AB89A8FEF8FB9B4\n" +
        ":100370008AE28DB980EF8EB908958091D2000895F8\n" +
        ":100380008EB928E23CE08BE240E256E09091B10069\n" +
        ":100390009923E1F0932F9A95F1F78DB9B29BFECF97\n" +
        ":1003A0009091B1009923A1F0952F9A95F1F78DB90D\n" +
        ":1003B000769BECCF8091B100882361F08CE08A9528\n" +
        ":1003C000F1F78FB19FEF9FB9B89A0895922FE3CFBD\n" +
        ":1003D000942FEBCF88E2F3CFC098C29AB29BFECFA6\n" +
        ":1003E0008091B1008823A1F086E08A95F1F7C09A48\n" +
        ":1003F0008091B100882371F08CE08A95F1F79EB16D\n" +
        ":10040000892F807295FD08C098E09093D2000895DE\n" +
        ":1004100080E2EBCF88E2F1CF81E00895DF92EF92A6\n" +
        ":10042000FF920F931F93CF93DF93EC01162F042FAE\n" +
        ":1004300081E08093D200888180FD03C083E08093B7\n" +
        ":10044000D200C29AB29BFECF8091B100882359F1AD\n" +
        ":1004500086E08A95F1F7C0988091B100882329F150\n" +
        ":1004600086E08A95F1F7C298C09A779B20C0DD2478\n" +
        ":10047000DA947E018FEFE81AF80A8091D200837037\n" +
        ":1004800091F1C29888818FB980EF7ADFB8988EEFAA\n" +
        ":1004900077DF80FF1CC09091D200892F817090FF80\n" +
        ":1004A00012C086E005C088E2D4CF80E2DACF87E0D0\n" +
        ":1004B0008093D20080E0DF91CF911F910F91FF9048\n" +
        ":1004C000EF90DF90089595E09093D200F4CF809163\n" +
        ":1004D000D2008E7F8093D2001150E70151F60111B6\n" +
        ":1004E0007BDF81E0E8CFB89880EF4ADF8883113066\n" +
        ":1004F00021F4DFB88EEF44DFEFCF1FB8FBCF909130\n" +
        ":10050000B3009F5F9F702091B2002917E1F3E92F9C\n" +
        ":10051000F0E0ED51FF4F80839093B30008958091F8\n" +
        ":10052000B4009091B5009817E1F3E091B400EF5F4B\n" +
        ":10053000EF70E093B400F0E0ED52FF4F808108953A\n" +
        ":100540009091B4008091B500891B8F7008959091AF\n" +
        ":10055000B3008091B2009F5F891B8F7008951F9236\n" +
        ":100560000F920FB60F9211240F931F932F933F9367\n" +
        ":100570004F935F936F937F938F939F93AF93BF93AB\n" +
        ":10058000CF93EF93FF930091BE001091BF00011530\n" +
        ":10059000110561F0C091B5008091B4008C1731F065\n" +
        ":1005A000CFDF90E0F8010995C093B4001092B60037\n" +
        ":1005B000B898B29B1AC0B09BFCCF88EA8DB980EF87\n" +
        ":1005C0008EB9FF91EF91CF91BF91AF919F918F9194\n" +
        ":1005D0007F916F915F914F913F912F911F910F915B\n" +
        ":1005E0000F900FBE0F901F90189588EFE7CF1F92C6\n" +
        ":1005F0000F920FB60F9211240F931F932F933F93D7\n" +
        ":100600004F935F936F937F938F939F93AF93BF931A\n" +
        ":10061000CF93EF93FF938091B600823009F476C0B8\n" +
        ":10062000C8F4882399F1813009F456C0FF91EF9105\n" +
        ":10063000CF91BF91AF919F918F917F916F915F917A\n" +
        ":100640004F913F912F911F910F910F900FBE0F90DF\n" +
        ":100650001F901895843009F45FC0B8F1853031F7E8\n" +
        ":1006600084E08093B6009FB18091B5008F5F8F705A\n" +
        ":100670002091B400281709F470C08093B500E09170\n" +
        ":10068000B500F0E0ED52FF4F908319C08FB1882381\n" +
        ":1006900031F08FB186959091B700891319C0789B7E\n" +
        ":1006A00012C0E091C000F091C100309729F0809114\n" +
        ":1006B000B3008093B200099581E08093B6001FB823\n" +
        ":1006C000B89A8EE721C084E0F8CF8FB1882321F05B\n" +
        ":1006D000B89888EA8DB917C08091B2009091B300A4\n" +
        ":1006E0009817B1F38091B2008F5F8F708093B20042\n" +
        ":1006F000E091B200F0E0ED51FF4F80818FB982E0D0\n" +
        ":100700008093B600B89A80E78EB990CF83E080934B\n" +
        ":10071000B600B8981FB8D5CF85E08093B600B898DA\n" +
        ":1007200080E78EB90091BE001091BF000115110540\n" +
        ":1007300009F47CCFC091B5008091B4008C1709F406\n" +
        ":1007400075CF8EB18E7AE9F3759B70CFF9DE90E0AC\n" +
        ":10075000F8010995C093B40069CFB898B2CF1F9241\n" +
        ":100760000F920FB60F9211242F933F934F935F93E5\n" +
        ":100770006F937F938F939F93AF93BF93EF93FF9369\n" +
        ":100780008091B8009091B900892B29F0E091B800D0\n" +
        ":10079000F091B9000995FF91EF91BF91AF919F91B1\n" +
        ":1007A0008F917F916F915F914F913F912F910F901A\n" +
        ":1007B0000FBE0F901F9018951092BD001092BC00B4\n" +
        ":1007C0001092BB00CFCD81E08093BB00E09161002F\n" +
        ":1007D000F0916200660F60838093BD008093BC003F\n" +
        ":1007E0000895F1CF462F6091BC00809161009091F7\n" +
        ":1007F000620014DE1092BD001092BC001092BB008B\n" +
        ":10080000811109C0BADD853041F0863041F0813078\n" +
        ":1008100039F084E0089580E0089583E0089582E04F\n" +
        ":10082000089561E0DFCFCF93C62F8091BB0088236E\n" +
        ":10083000E1F08091BC00803220F090E080E0CF9128\n" +
        ":100840000895E091BD008091610090916200E80FF1\n" +
        ":10085000F92FF11D60838091BD008F5F8093BD00F3\n" +
        ":100860008093BC0081E090E0EACF71DE882329F319\n" +
        ":100870008C2F45DEF7CF4F925F926F927F92AF92AF\n" +
        ":10088000BF92CF92EF92FF920F931F93CF93DF937C\n" +
        ":100890005C01F62ED42F28013901EE20D9F093DF28\n" +
        ":1008A000CE2DC43008F0C3E0C15088F08C2F880FE3\n" +
        ":1008B000880F880FA301920104C05695479537957C\n" +
        ":1008C00027958A95D2F7B901C501ADDFEDCF60E07C\n" +
        ":1008D000C50188DFDF5FD13208F0D0E2E09161002E\n" +
        ":1008E000F09162008F2D880F816080834C2D6D2FD9\n" +
        ":1008F000809161009091620091DD91E09093BD0044\n" +
        ":10090000811110C09093BC00DF91CF911F910F9186\n" +
        ":10091000FF90EF90CF90BF90AF907F906F905F90DF\n" +
        ":100920004F900895D093BC008FEF8D0FEDCFCF92F5\n" +
        ":10093000EF920F931F93C22EE12C00E010E098017C\n" +
        ":100940009ADF1F910F91EF90CF90089521E0EFCFA4\n" +
        ":100950008091BC00882329F09091BD00891B990BE0\n" +
        ":100960000895EEDD90E00895F3DF892BA9F08091E2\n" +
        ":10097000BC00882371F02091BD00E0916100F091EE\n" +
        ":100980006200E20FF11D808190E02F5F2093BD0097\n" +
        ":100990000895C5DD90E008958FEF9FEF0895A8D0EA\n" +
        ":1009A00002D049D0FECF8AEB90E006DF60E570E030\n" +
        ":1009B0008AEB90E016DF65EA8AEB90E034DF6CE3C7\n" +
        ":1009C0008AEB90E030DF8AEB90E02BDF8093C3006E\n" +
        ":1009D00042E050E060E570E08AEB90E0B7DF8093A2\n" +
        ":1009E000C4008AEB90E0B4DF892B09F18AEB90E038\n" +
        ":1009F000BBDF8093C5008AEB90E0AADF892BC9F0AA\n" +
        ":100A00008AEB90E0B1DF8093C60061E570E08AEB8D\n" +
        ":100A100090E0E7DE60E08AEB90E005DF8AEB90E0B3\n" +
        ":100A200000DF8093C70081E08093C20008958EEEBE\n" +
        ":100A3000E0CF8EEEE8CF08951F921FB61F921124CB\n" +
        ":100A40002F933F938F939F93AF93BF938091CA004F\n" +
        ":100A50009091CB00A091CC00B091CD003091C90015\n" +
        ":100A600026E0230F2D3760F129E8230F0396A11DFF\n" +
        ":100A7000B11D2093C9008093CA009093CB00A0932E\n" +
        ":100A8000CC00B093CD008091CE009091CF00A0918A\n" +
        ":100A9000D000B091D1000196A11DB11D8093CE0070\n" +
        ":100AA0009093CF00A093D000B093D100BF91AF91AD\n" +
        ":100AB0009F918F913F912F911F901FBE1F9018956E\n" +
        ":100AC0000296A11DB11DD5CF10BE8CB581788CBD0D\n" +
        ":100AD0001FBC1EBC1BBC1DBC89B78B7989BF84E6BB\n" +
        ":100AE00088BF80E48CBD8FEF8DBD87EC80BF0895FB\n" +
        ":100AF00083E08ABD83BF789489B7826089BF80E430\n" +
        ":100B00008CBD8FEF8DBD87EC80BF86E886B90895D8\n" +
        ":100B1000EE0FFF1F0590F491E02D0994F894FFCF9C\n" +
        ":100B2000FFD300000000009E0036005F0081006CD3\n" +
        ":040B300000BA000007\n" +
        ":00000001FF\n";

    [Test(Description = "ATTinyCore Wire as a USI_TWI_Master writes to and reads from a slave played on SDA and SCL")]
    public void TwiMasterWritesAndReads()
    {
        Boot(TwiMasterHex);
        var slave = new HostTwiSlave(_portB, 0x50, [0x77, 0x88]);

        RunUntil(() => Cpu.Mmio.Data[0xc2] != 0);

        Assert.Multiple(() =>
        {
            Assert.That(slave.Received, Is.EqualTo(new byte[] { 0xa5, 0x3c }), "bytes the slave received");
            Assert.That(Cpu.Mmio.Data[0xc3], Is.Zero, "endTransmission: success");
            Assert.That(Cpu.Mmio.Data[0xc4], Is.EqualTo(2), "requestFrom: 2 bytes");
            Assert.That(Cpu.Mmio.Data[0xc5], Is.EqualTo(0x77));
            Assert.That(Cpu.Mmio.Data[0xc6], Is.EqualTo(0x88));
            Assert.That(Cpu.Mmio.Data[0xc7], Is.Not.Zero, "endTransmission to an absent address fails");
            Assert.That(slave.Starts, Is.EqualTo(3));
            Assert.That(slave.Stops, Is.EqualTo(3));
        });
    }

    // Wire.begin (0x26) as a USI_TWI_Slave: onReceive stores the bytes in received[4] at 0xC2 and
    // their number in count at 0xC1; onRequest answers received[0] + 1, then 0x99.
    const string TwiSlaveHex =
        ":100000000FC000C332C048C130C0C6C32EC0E3C059\n" +
        ":100010002CC02BC02AC029C028C0F4C13BC2140187\n" +
        ":1000200011241FBECFE5D2E0DEBFCDBF10E0A0E6B9\n" +
        ":10003000B0E0E0E8F8E002C005900D92A437B10707\n" +
        ":10004000D9F720E0A4E7B0E001C01D92AF3EB207AF\n" +
        ":10005000E1F710E0C0E1D0E003C02197FE0108D431\n" +
        ":10006000CF30D107D1F75DD309C4CACFCF92DF9289\n" +
        ":10007000EF92FF920F931F93CF93DF936C017B015D\n" +
        ":10008000E40EF51E10E000E06E157F0571F0EB0147\n" +
        ":10009000D601ED91FC910190F081E02D6991C601AE\n" +
        ":1000A0000995080F191FBE01EFCFC801DF91CF914D\n" +
        ":1000B0001F910F91FF90EF90DF90CF900895DC019A\n" +
        ":1000C0001F96ED91FC9180A191A122A133A1821BE9\n" +
        ":1000D000930B8F7199270895DC011F96ED91FC9188\n" +
        ":1000E00020A131A182A193A12817390739F082A15B\n" +
        ":1000F00093A1E80FF91F808190E008958FEF9FEFA3\n" +
        ":100100000895DC011F96ED91FC9120A131A182A1FF\n" +
        ":1001100093A12817390779F0A2A1B3A1AE0FBF1F91\n" +
        ":100120008C9122A133A12F5F3F4F2F71332733A32F\n" +
        ":1001300022A390E008958FEF9FEF08952FB7F894D2\n" +
        ":10014000FC01458556853AE06095089420F478B323\n" +
        ":10015000752378BB04C078B3742B78BB000021D022\n" +
        ":1001600020D01FD01ED066953A9581F72FBF81E031\n" +
        ":1001700090E0089508954091800020E038E011D08B\n" +
        ":1001800010D00FD00ED00DD0889476B3742309F020\n" +
        ":10019000089427953A9509F0F3CF03D002D0822F27\n" +
        ":1001A000089580918500982F9A95F1F70895FB01A5\n" +
        ":1001B00020A131A12F5F3F4F2F71332742A153A1BF\n" +
        ":1001C0004217530739F0A0A1B1A1A60FB71F8C9316\n" +
        ":1001D00031A320A308951F920F920FB60F921124FE\n" +
        ":1001E0002F933F934F935F936F937F938F939F933F\n" +
        ":1001F000AF93BF93EF93FF93BEDF60918300709145\n" +
        ":100200008400D5DF449AFF91EF91BF91AF919F9108\n" +
        ":100210008F917F916F915F914F913F912F910F90AF\n" +
        ":100220000FBE0F901F901895E4E7F0E01382128242\n" +
        ":1002300088EE93E0A0E0B0E084839583A683B78343\n" +
        ":1002400088E690E09183808386E890E0908B8787B2\n" +
        ":1002500082E0848781E085878EEF8687118A089502\n" +
        ":10026000909160009F3FB9F0981711F08F3F99F47B\n" +
        ":1002700089B78B7989BFD8D2E091AB00F091AC00FF\n" +
        ":10028000309731F08091AA009081809589238083F6\n" +
        ":100290008FEF8093600008951F920F920FB60F9218\n" +
        ":1002A00011242F933F934F935F936F937F938F937B\n" +
        ":1002B0009F93AF93BF93EF93FF938091AD00909185\n" +
        ":1002C000AE00A091AF00B091B000892B8A2B8B2B90\n" +
        ":1002D00061F18091AD009091AE00A091AF00B0911E\n" +
        ":1002E000B000181619061A061B0694F58091AD0089\n" +
        ":1002F0009091AE00A091AF00B091B0000197A1091C\n" +
        ":10030000B1098093AD009093AE00A093AF00B0937D\n" +
        ":10031000B0008091AD009091AE00A091AF00B0917F\n" +
        ":10032000B000892B8A2B8B2B99F48FEF99DFFF91EB\n" +
        ":10033000EF91BF91AF919F918F917F916F915F915D\n" +
        ":100340004F913F912F910F900FBE0F901F901895D6\n" +
        ":100350009091AA00E091AB00F091AC0080818927D8\n" +
        ":100360008083E5CF1092B3001092B4001092B100D8\n" +
        ":100370001092B2000895CF93C82FF4DFC093B60057\n" +
        ":100380001092C0001092BF001092BE001092BD00EB\n" +
        ":10039000C29AC09ABA9AB89888EA8DB980EF8EB995\n" +
        ":1003A000CF9108959091B2009F5F9F702091B1000E\n" +
        ":1003B0002917E1F3E92FF0E0E152FF4F808390939A\n" +
        ":1003C000B20008958091B3009091B4009817E1F3C2\n" +
        ":1003D000E091B300EF5FEF70E093B300F0E0E15322\n" +
        ":1003E000FF4F808108959091B3008091B400891BE4\n" +
        ":1003F0008F7008959091B2008091B1009F5F891B2A\n" +
        ":100400008F7008951F920F920FB60F9211240F93C1\n" +
        ":100410001F932F933F934F935F936F937F938F938C\n" +
        ":100420009F93AF93BF93CF93EF93FF930091BD0042\n" +
        ":100430001091BE000115110561F0C091B4008091CA\n" +
        ":10044000B3008C1731F0CFDF90E0F8010995C0932D\n" +
        ":10045000B3001092B500B898B29B1AC0B09BFCCF05\n" +
        ":1004600088EA8DB980EF8EB9FF91EF91CF91BF915E\n" +
        ":10047000AF919F918F917F916F915F914F913F913C\n" +
        ":100480002F911F910F910F900FBE0F901F901895F5\n" +
        ":1004900088EFE7CF1F920F920FB60F9211240F93A0\n" +
        ":1004A0001F932F933F934F935F936F937F938F93FC\n" +
        ":1004B0009F93AF93BF93CF93EF93FF938091B5003A\n" +
        ":1004C000823009F476C0C8F4882399F1813009F4A8\n" +
        ":1004D00056C0FF91EF91CF91BF91AF919F918F91B6\n" +
        ":1004E0007F916F915F914F913F912F911F910F914C\n" +
        ":1004F0000F900FBE0F901F901895843009F45FC0C5\n" +
        ":10050000B8F1853031F784E08093B5009FB18091D8\n" +
        ":10051000B4008F5F8F702091B300281709F470C06A\n" +
        ":100520008093B400E091B400F0E0E153FF4F90837A\n" +
        ":1005300019C08FB1882331F08FB186959091B600A4\n" +
        ":10054000891319C0789B12C0E091BF00F091C000E0\n" +
        ":10055000309729F08091B2008093B100099581E035\n" +
        ":100560008093B5001FB8B89A8EE721C084E0F8CF19\n" +
        ":100570008FB1882321F0B89888EA8DB917C080918F\n" +
        ":10058000B1009091B2009817B1F38091B1008F5FE4\n" +
        ":100590008F708093B100E091B100F0E0E152FF4F25\n" +
        ":1005A00080818FB982E08093B500B89A80E78EB9D8\n" +
        ":1005B00090CF83E08093B500B8981FB8D5CF85E081\n" +
        ":1005C0008093B500B89880E78EB90091BD00109176\n" +
        ":1005D000BE000115110509F47CCFC091B4008091D3\n" +
        ":1005E000B3008C1709F475CF8EB18E7AE9F3759B41\n" +
        ":1005F00070CFF9DE90E0F8010995C093B30069CFA0\n" +
        ":10060000B898B2CF1F920F920FB60F9211242F936A\n" +
        ":100610003F934F935F936F937F938F939F93AF938A\n" +
        ":10062000BF93EF93FF938091B7009091B800892B0F\n" +
        ":1006300029F0E091B700F091B8000995FF91EF9192\n" +
        ":10064000BF91AF919F918F917F916F915F914F91EA\n" +
        ":100650003F912F910F900FBE0F901F901895862FEE\n" +
        ":100660001092BC001092BB001092BA0084CEF7CF5B\n" +
        ":10067000CF93C62F8091BA008823E1F08091BB0010\n" +
        ":10068000803220F090E080E0CF910895E091BC00AE\n" +
        ":100690008091610090916200E80FF92FF11D608355\n" +
        ":1006A0008091BC008F5F8093BC008093BB0081E091\n" +
        ":1006B00090E0EACF9FDE882329F38C2F73DEF7CFFB\n" +
        ":1006C0008091BB00882329F09091BC00891B990B75\n" +
        ":1006D000089589DE90E00895F3DF892BA9F08091D9\n" +
        ":1006E000BB00882371F02091BC00E0916100F09183\n" +
        ":1006F0006200E20FF11D808190E02F5F2093BC002B\n" +
        ":10070000089560DE90E008958FEF9FEF0895709355\n" +
        ":10071000BE006093BD0008957093C0006093BF0059\n" +
        ":10072000089596D029D037D0FECF89EB90E0C8DF6E\n" +
        ":10073000892B99F089EB90E0CFDF9091C100943044\n" +
        ":1007400030F4E091C100F0E0EE53FF4F80838091E0\n" +
        ":10075000C1008F5F8093C100E8CF8091C2008F5F9E\n" +
        ":100760008093630008956091630089EB90E080DFDF\n" +
        ":1007700069E989EB90E07CCF66E270E089EB90E07C\n" +
        ":1007800076DF65E973E089EB90E0C1DF63EB73E04E\n" +
        ":1007900089EB90E0C1CF08951F921FB61F921124DC\n" +
        ":1007A0002F933F938F939F93AF93BF938091C700F5\n" +
        ":1007B0009091C800A091C900B091CA003091C600C4\n" +
        ":1007C00026E0230F2D3760F129E8230F0396A11DA2\n" +
        ":1007D000B11D2093C6008093C7009093C800A093DA\n" +
        ":1007E000C900B093CA008091CB009091CC00A09139\n" +
        ":1007F000CD00B091CE000196A11DB11D8093CB001C\n" +
        ":100800009093CC00A093CD00B093CE00BF91AF9158\n" +
        ":100810009F918F913F912F911F901FBE1F90189510\n" +
        ":100820000296A11DB11DD5CF10BE8CB581788CBDAF\n" +
        ":100830001FBC1EBC1BBC1DBC89B78B7989BF84E65D\n" +
        ":1008400088BF80E48CBD8FEF8DBD87EC80BF08959D\n" +
        ":1008500083E08ABD83BF789489B7826089BF80E4D2\n" +
        ":100860008CBD8FEF8DBD87EC80BF86E886B908957B\n" +
        ":10087000EE0FFF1F0590F491E02D0994F894FFCF3F\n" +
        ":10088000FFCF0042000000009E0036005F008100A4\n" +
        ":040890006C00BA003E\n" +
        ":00000001FF\n";

    [Test(Description = "ATTinyCore Wire as a USI_TWI_Slave receives a write and answers a read from a master played on SDA and SCL")]
    public void TwiSlaveAnswersAMaster()
    {
        Boot(TwiSlaveHex);
        _runner.RunCycles(20_000);
        var master = new HostTwiMaster(this);

        master.Start();
        var addressAck = master.Write(0x26 << 1);
        var dataAck = master.Write(0x11) & master.Write(0x22);
        master.Stop();
        RunUntil(() => Cpu.Mmio.Data[0xc1] == 2, 200_000);

        master.Start();
        var readAck = master.Write((0x26 << 1) | 1);
        var first = master.Read(true);
        var second = master.Read(false);
        master.Stop();

        master.Start();
        var otherAck = master.Write(0x27 << 1);
        master.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(addressAck && dataAck && readAck, Is.True, "the slave acknowledged its address and the data");
            Assert.That(Cpu.Mmio.Data.AsSpan(0xc2, 2).ToArray(), Is.EqualTo(new byte[] { 0x11, 0x22 }), "bytes the slave received");
            Assert.That(first, Is.EqualTo(0x12));
            Assert.That(second, Is.EqualTo(0x99));
            Assert.That(otherAck, Is.False, "another address is not acknowledged");
        });
    }

    /// <summary>A TWI master played by the host on SDA and SCL; it waits while the slave holds SCL low.</summary>
    private sealed class HostTwiMaster(UsiFirmware test)
    {
        private const int HalfBit = 40; // 100 kHz at 8 MHz

        private void Run(int cycles) => test._runner.RunCycles(cycles);

        private void Set(byte pin, bool high) => test._portB.SetPinValue(pin, high);

        private void ReleaseScl()
        {
            Set(SCL, true);
            test.RunUntil(() => test._portB.GetPinState(SCL) != PinState.Low, 200_000);
            Run(HalfBit);
        }

        private void Clock()
        {
            ReleaseScl();
            Set(SCL, false);
            Run(HalfBit);
        }

        public void Start()
        {
            Set(SDA, true);
            ReleaseScl();
            Set(SDA, false);
            Run(HalfBit);
            Set(SCL, false);
            Run(HalfBit);
        }

        public void Stop()
        {
            Set(SDA, false);
            Run(HalfBit);
            ReleaseScl();
            Set(SDA, true);
            Run(4 * HalfBit);
        }

        public bool Write(int value)
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                Set(SDA, (value & (1 << bit)) != 0);
                Run(HalfBit);
                Clock();
            }

            Set(SDA, true);
            Run(HalfBit);
            ReleaseScl();
            var ack = !test.Bus(SDA);
            Set(SCL, false);
            Run(HalfBit);
            return ack;
        }

        public byte Read(bool ack)
        {
            Set(SDA, true);
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                Run(HalfBit);
                ReleaseScl();
                value = (value << 1) | (test.Bus(SDA) ? 1 : 0);
                Set(SCL, false);
            }

            Run(HalfBit);
            Set(SDA, !ack);
            Run(HalfBit);
            Clock();
            Set(SDA, true);
            return (byte)value;
        }
    }

    /// <summary>A TWI slave played by the host: it reads SDA on rising SCL edges and changes it while SCL is low.</summary>
    private sealed class HostTwiSlave
    {
        private readonly GpioPort _port;
        private readonly byte _address;
        private readonly byte[] _replies;
        private bool _active, _addressFrame, _reading, _masterAck;
        private int _pulse, _shift, _sent;

        public readonly List<byte> Received = [];
        public int Starts, Stops;

        public HostTwiSlave(GpioPort port, byte address, byte[] replies)
        {
            _port = port;
            _address = address;
            _replies = replies;
            port.AddPinInputListener(SDA, SdaChanged);
            port.AddPinInputListener(SCL, SclChanged);
        }

        private bool Line(byte pin) => _port.GetPinState(pin) switch
        {
            PinState.Low => false,
            PinState.High => true,
            _ => _lineLow != pin,
        };

        // The host drives SDA low through SetPinValue; the tiny reads it while its SDA is an input
        private int _lineLow = -1;

        private void Drive(bool high)
        {
            if (high)
            {
                // The bus pull-up: "Pull-ups on the SDA and SCL port pin are disabled in Two-wire mode" (Table 15-1)
                _lineLow = -1;
                _port.SetPinValue(SDA, true);
            }
            else
            {
                _lineLow = SDA;
                _port.SetPinValue(SDA, false);
            }
        }

        private void Present(int bit) => Drive(((_sent < _replies.Length ? _replies[_sent] : 0xff) & (1 << bit)) != 0);

        private void SdaChanged(bool high)
        {
            if (!Line(SCL)) return;
            if (high)
            {
                Stops++;
                _active = false;
                return;
            }

            Starts++;
            _active = _addressFrame = true;
            _pulse = _shift = 0;
        }

        private void SclChanged(bool high)
        {
            if (!_active) return;
            var transmitting = _reading && !_addressFrame;
            if (high)
            {
                _pulse++;
                var sda = Line(SDA);
                if (_pulse <= 8 && !transmitting) _shift = (_shift << 1) | (sda ? 1 : 0);
                if (_pulse == 9 && transmitting) _masterAck = !sda;
                return;
            }

            if (_pulse == 8)
            {
                if (_addressFrame)
                {
                    _active = _shift >> 1 == _address;
                    _reading = (_shift & 1) != 0;
                    if (_active) Drive(false);
                }
                else if (transmitting)
                {
                    _sent++;
                    Drive(true);
                }
                else
                {
                    Received.Add((byte)_shift);
                    Drive(false);
                }
            }
            else if (_pulse == 9)
            {
                var afterAddress = _addressFrame;
                _addressFrame = false;
                _pulse = _shift = 0;
                if (_reading && (afterAddress || _masterAck))
                {
                    Present(7);
                }
                else
                {
                    Drive(true);
                    _active = !_reading;
                }
            }
            else if (transmitting && _pulse > 0)
            {
                Present(7 - _pulse);
            }
        }
    }
}
