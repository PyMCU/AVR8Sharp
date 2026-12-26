using AVR8Sharp.Core;

namespace AVR8Sharp.Core.Peripherals;

/// <summary>
/// Flash self-programming: SPMCSR and the SPM instruction (temporary page buffer, page erase,
/// page write, RWW section re-enable, boot lock bits), the configuration memory LPM reads after
/// SIGRD or BLBSET (fuses, lock bits, signature row) and, on the megas, the boot section: the
/// BOOTRST reset vector and the IVSEL/IVCE move of the interrupt vectors in MCUCR.
/// The fuses, lock bits and signature row start from the config and can be changed by the host.
/// Besides BOOTRST, BOOTSZ and SELFPRGEN, the fuses drive CKDIV8 (the reset value of CLKPR) and
/// WDTON (the watchdog always on) on the clock and watchdog mounted on the same CPU, and a reset
/// loads the calibration byte of the signature row into OSCCAL.
/// </summary>
public class SelfProgrammingPeripheral
{
    public const byte SPMEN = 1 << 0;
    public const byte PGERS = 1 << 1;
    public const byte PGWRT = 1 << 2;
    /// <summary>BLBSET on the megas, RFLB on the ATtinies.</summary>
    public const byte BLBSET = 1 << 3;
    /// <summary>RWWSRE on the megas, CTPB on the ATtinies.</summary>
    public const byte RWWSRE = 1 << 4;
    /// <summary>SIGRD on the megas, RSIG on the ATtinies.</summary>
    public const byte SIGRD = 1 << 5;
    public const byte RWWSB = 1 << 6;
    public const byte SPMIE = 1 << 7;
    const byte IVCE = 1 << 0;
    const byte IVSEL = 1 << 1;
    const byte EEPE = 1 << 1;
    const byte Commands = SIGRD | RWWSRE | BLBSET | PGWRT | PGERS | SPMEN;
    const ushort Rampz = 0x5b;

    /// <summary>
    /// Page erase, page write and lock bit write time: the datasheets give 3.7 ms to 4.5 ms
    /// ("SPM Programming Time"); the middle is used. It is timed by the calibrated RC oscillator,
    /// so the cycles scale with the CPU clock.
    /// </summary>
    public const double ProgrammingTimeSeconds = 0.0041;

    /// <summary>
    /// ATmega328P: 128-byte pages, boot section of 256 to 2048 words (BOOTSZ), SPM READY at word 0x32.
    /// Fuses as on an Arduino Uno (low 0xFF, high 0xDE, extended 0xFD, lock 0x0F, which reads 0xCF),
    /// except BOOTRST, which starts unprogrammed (high 0xDF) so a reset starts at address 0.
    /// </summary>
    // "Start-up Time from Power-down" of a crystal or a ceramic resonator, by CKSEL0 and SUT1:0: the same
    // table in every datasheet (ATmega328P "Start-up Times for the Low Power Crystal Oscillator Clock Selection")
    private static int CrystalStartUp(int low) => (low & 1, low >> 4 & 3) switch
    {
        (0, 0) or (0, 1) => 258,
        (0, _) or (1, 0) => 1024,
        _ => 16384,
    };

    /// <summary>
    /// ATmega48/88/168/328 and ATmega640/1280/2560, SUT1:0 in bits 5:4 and CKSEL3:0 in bits 3:0 of the low fuse:
    /// a crystal 258, 1K or 16K CK; a 32 kHz crystal 1K CK (CKSEL 0100) or 32K CK (0101); the internal
    /// oscillators and an external clock 6 CK.
    /// </summary>
    public static int MegaStartUpCycles(byte lowFuse, uint frequencyHz) => (lowFuse & 0x0f) switch
    {
        >= 6 => CrystalStartUp(lowFuse),
        5 => 32768,
        4 => 1024,
        _ => 6,
    };

    /// <summary>
    /// ATtiny25/45/85 and ATtiny24/44/84: a crystal (CKSEL 1000 to 1111) as on the megas; the 32 kHz crystal
    /// (0110) 1K CK, or 32K CK with SUT = 10; the ATtiny85's PLL clock (0001) "14CK + 1K (1024) CK + 4 ms", with
    /// 16K for SUT0 and 64 ms for SUT1; the ATtiny15 mode (0011) 1 CK with SUT = 11; the internal oscillators and an
    /// external clock 6 CK.
    /// </summary>
    public static int AttinyStartUpCycles(byte lowFuse, uint frequencyHz)
    {
        var sut = lowFuse >> 4 & 3;
        return (lowFuse & 0x0f) switch
        {
            >= 8 => CrystalStartUp(lowFuse),
            6 => sut == 2 ? 32768 : 1024,
            // ATtiny15 mode: "1 CK" from power-down with SUT1:0 = 11, 6 CK with the others (Table 6-8)
            3 => sut == 3 ? 1 : 6,
            1 => 14 + ((sut & 1) != 0 ? 16384 : 1024) + (int)(frequencyHz / 1000 * ((sut & 2) != 0 ? 64u : 4u)),
            _ => 6,
        };
    }

    // The time-out delay tTOUT, in watchdog oscillator cycles ("Number of Watchdog Oscillator Cycles": 0, 512 and
    // 8K (8,192), the 4.1 ms and 65 ms of the tables), of the rows "14CK", "14CK + 4.1ms" and "14CK + 65ms" by SUT1:0.
    // SUT1:0 = 11 is "Reserved" in those tables: the longest delay stands for it.
    private static readonly int[] TimeOutBySut = [0, 512, 8192, 8192];

    // "Start-up Times for the Low Power Crystal Oscillator Clock Selection" (and the full swing one), by CKSEL0 and SUT1:0:
    // 14CK + 4.1ms, + 65ms, 14CK, + 4.1ms, + 65ms, 14CK, + 4.1ms, + 65ms
    private static readonly int[] CrystalTimeOut = [512, 8192, 0, 512, 8192, 0, 512, 8192];

    // "If the RSTDISBL fuse is programmed, this start-up time will be increased to 14CK + 4.1ms to ensure programming
    // mode can be entered": the 14CK row (SUT1:0 = 00) of the internal oscillators
    private static int RcTimeOut(int sut, bool rstdisbl) => sut == 0 && rstdisbl ? 512 : TimeOutBySut[sut];

    private static (int Ck, int Wdt) MegaResetTimeOut(byte low, bool rstdisbl, int lowFrequencyCrystalCk)
    {
        var sut = low >> 4 & 3;
        return (low & 0x0f) switch
        {
            >= 6 => (CrystalStartUp(low) + 14, CrystalTimeOut[(low & 1) * 4 + sut]),
            // "Low Frequency Crystal Oscillator": 1K CK (CKSEL 0100) or 32K CK (0101), then the additional delay
            5 => (32768 + lowFrequencyCrystalCk, TimeOutBySut[sut]),
            4 => (1024 + lowFrequencyCrystalCk, TimeOutBySut[sut]),
            // The calibrated RC oscillator (0010) and the 128 kHz oscillator (0011) have the RSTDISBL note; the external clock does not
            var cksel => (6 + 14, cksel is 2 or 3 ? RcTimeOut(sut, rstdisbl) : TimeOutBySut[sut]),
        };
    }

    /// <summary>
    /// The delay of a reset on the ATmega48/88/168/328, in clock source cycles and watchdog oscillator cycles: the start-up
    /// time and the "Additional Delay from Reset" of Tables 9-4, 9-6, 9-9/9-10, 9-12, 9-14 and 9-16. The low frequency
    /// crystal adds 4 CK there, not 14.
    /// </summary>
    public static (int Ck, int Wdt) Atmega328PResetTimeOut(byte lowFuse, bool rstdisbl) => MegaResetTimeOut(lowFuse, rstdisbl, 4);

    /// <summary>The same for the ATmega640/1280/2560 (Tables 10-4 to 10-14), whose low frequency crystal adds 14 CK and which has no RSTDISBL.</summary>
    public static (int Ck, int Wdt) Atmega2560ResetTimeOut(byte lowFuse, bool rstdisbl) => MegaResetTimeOut(lowFuse, false, 14);

    /// <summary>
    /// The same for the ATtiny25/45/85 (Tables 6-3 to 6-13) and ATtiny24/44/84 (Tables 6-3 to 6-10): the PLL clock (0001)
    /// "14CK + 1K (1024) CK + 4 ms" or with 16K CK and 64 ms from power-down, and 4 ms more from reset; the calibrated
    /// oscillator in ATtiny15 mode (0011) 64 ms, 64 ms, 4 ms or 14CK by SUT; the low frequency crystal (0110) 1K, 1K or
    /// 32K CK with 4 ms, 64 ms, 64 ms and no 14CK.
    /// </summary>
    public static (int Ck, int Wdt) AttinyResetTimeOut(byte lowFuse, bool rstdisbl)
    {
        var sut = lowFuse >> 4 & 3;
        return (lowFuse & 0x0f) switch
        {
            >= 8 => (CrystalStartUp(lowFuse) + 14, CrystalTimeOut[(lowFuse & 1) * 4 + sut]),
            6 => (sut == 2 ? 32768 : 1024, sut == 0 ? 512 : 8192),
            1 => (14 + ((sut & 1) != 0 ? 16384 : 1024), ((sut & 2) != 0 ? 8192 : 512) + 512),
            3 => ((sut == 3 ? 1 : 6) + 14, sut switch { 0 or 1 => 8192, 2 => 512, _ => rstdisbl ? 512 : 0 }),
            var cksel => (6 + 14, cksel is 2 or 4 ? RcTimeOut(sut, rstdisbl) : TimeOutBySut[sut]),
        };
    }

    /// <summary>
    /// The same for the ATtiny13A (Tables 6-3, 6-5 and 6-6), CKSEL1:0 in low fuse bits 1:0 and SUT1:0 in bits 3:2: 6 CK, then
    /// 14CK and the delay of SUT; the RSTDISBL note on the internal oscillators.
    /// </summary>
    public static (int Ck, int Wdt) Attiny13ResetTimeOut(byte lowFuse, bool rstdisbl)
    {
        var sut = lowFuse >> 2 & 3;
        return (6 + 14, (lowFuse & 3) != 0 ? RcTimeOut(sut, rstdisbl) : TimeOutBySut[sut]);
    }

    // Fuse word bits: CKSEL3:0 in bits 3:0 and CKOUT in bit 6 of the low fuse, RSTDISBL in bit 7 of the high fuse (bit 15)
    private static bool Unprogrammed(int fuses, int bit) => (fuses >> bit & 1) != 0;

    /// <summary>
    /// ATmega328P: "XTAL1 ... Used for all chip clock sources except internal calibrated RC Oscillator", "XTAL2 ... Used
    /// as clock pin for crystal Oscillator or Low-frequency crystal Oscillator", "If PB7 is used as a clock pin, DDB7,
    /// PORTB7 and PINB7 will all read 0" (and PB6), "If PC6 is used as a reset pin, DDC6, PORTC6 and PINC6 will all read
    /// 0", and CLKO on PB0 "if the CKOUT Fuse is programmed, regardless of the PORTB0 and DDB0 settings". The 128 kHz
    /// oscillator is internal as the calibrated one is: neither needs a pin.
    /// </summary>
    public static FusePinSet[] Atmega328PFusePins(int fuses)
    {
        var cksel = fuses & 0x0f;
        var xtal1 = cksel is 2 or 3 ? 0 : 0x40;
        var xtal2 = cksel >= 4 ? 0x80 : 0;
        var reset = Unprogrammed(fuses, 15) ? 0x40 : 0;
        var clockOut = Unprogrammed(fuses, 6) ? 0 : 0x01;
        // Table 14-7: PC6 has PUOE RSTDISBL and PUOV 1, the reset pin's pull-up. Table 14-4, PB6 with an external clock:
        // DIEOE = "INTRC + AS2 + PCINT6 • PCIE0" (INTRC barred), DIEOV = "INTRC • AS2": the input is off awake and in
        // every sleep mode, PCINT6 or not, which the readZero mask already gives: no sleep term of its own
        return [new(0x25, (byte)(xtal1 | xtal2), 0, (byte)clockOut), new(0x28, (byte)reset, 0, 0, PullUp: (byte)reset)];
    }

    // ASSR: EXCLK bit 6, AS2 bit 5
    private static bool As2(Func<ushort, byte> read) => (read(0xb6) & 0x20) != 0;
    private static bool Exclk(Func<ushort, byte> read) => (read(0xb6) & 0x40) != 0;

    /// <summary>
    /// ATmega328P: "When the AS2 bit in ASSR is set (one) to enable asynchronous clocking of Timer/Counter2, pin PB6 is
    /// disconnected from the port, and becomes the input of the inverting Oscillator amplifier. In this mode, a crystal
    /// Oscillator is connected to this pin, and the pin can not be used as an I/O pin", and PB7 "When the AS2 bit in ASSR
    /// is set (one) and the EXCLK bit is cleared (zero)". Each pin's description ends with "If PB7 is used as a clock pin,
    /// DDB7, PORTB7 and PINB7 will all read 0" (PB6 the same), which covers TOSC as well as XTAL.
    /// </summary>
    public static FusePinSet[] Atmega328PStatePins(int fuses, Func<ushort, byte> read)
    {
        // An entry whatever AS2 says, so that clearing it gives the pins back. Table 14-4 overrides PB7 with AS2 alone
        // (PUOE = DDOE = "INTRC • EXTCK + AS2" barred as printed, PUOV = DDOV = 0, DIEOV = "(INTRC + EXTCK) • AS2" with AS2
        // barred: 0): with EXCLK set it is no clock pin, so its registers keep what is written, but its driver, pull-up and
        // input are off all the same. PB6 with AS2, EXCLK or not: DIEOV = "INTRC • AS2" (AS2 barred) = 0, off awake and
        // asleep. Both inputs are off in every mode, so neither has a sleep term of its own
        if (!As2(read)) return [new(0x25, 0, 0, 0)];
        return Exclk(read) ? [new(0x25, 0x40, 0x80, 0, NoPullUp: 0x80)] : [new(0x25, 0xc0, 0, 0)];
    }

    /// <summary>
    /// ATmega2560: "When the AS2 bit in ASSR is set (one) to enable asynchronous clocking of Timer/Counter2, pin PG4 is
    /// disconnected from the port ... and the pin can not be used as an I/O pin", the same for PG3, which Table 13-23
    /// overrides with "AS2 • EXCLK" (EXCLK cleared, as the ATmega328P's text says for TOSC2). No sentence says DDGn and
    /// PORTGn read 0: they keep what is written, and the digital input is disabled (DIEOE AS2, DIEOV 0 without EXCLK).
    /// </summary>
    /// <para>
    /// And the JTAG pins PF4 to PF7 (TCK, TMS, TDO, TDI): "When the JTAG interface is enabled, this pin can not be used as
    /// an I/O pin", enabled when "the JTAGEN Fuse is programmed" (high fuse bit 6) and JTD in MCUCR is zero. Table 13-19
    /// overrides their driver and their digital input (DIEOE JTAGEN, DIEOV 0); no sentence says DDFn and PORTFn read 0.
    /// </para>
    public static FusePinSet[] Atmega2560StatePins(int fuses, Func<ushort, byte> read)
    {
        var jtag = !Unprogrammed(fuses, 14) && (read(0x55) & 0x80) == 0;
        // Tables 13-22 and 13-23 give PG4 and PG3 PUOV 0; Table 13-19 gives PF7, PF5 and PF4 PUOV 1 ("the pull-up resistors
        // on pins PF7(TDI), PF5(TMS), and PF4(TCK) will be activated even if a Reset occurs") and PF6 PUOV 0
        // With EXCLK, PG4 keeps its digital input (DIEOE = AS2, DIEOV = EXCLK) and loses its driver and pull-up, and PG3
        // is a port pin (AS2 • EXCLK barred). DIEOE = AS2 overrides SLEEP as well, so PG4's input stays on in every sleep
        // mode; nothing behind it can show that (it has no pin change or external interrupt), so it has no sleep term
        var as2 = As2(read);
        var exclk = Exclk(read);
        byte oscillator = !as2 ? (byte)0 : exclk ? (byte)0x10 : (byte)0x18;
        return [new(0x34, 0, (byte)(as2 && !exclk ? 0x18 : 0), 0, NoPullUp: oscillator, Undriven: (byte)(as2 && exclk ? 0x10 : 0)),
            new(0x31, 0, (byte)(jtag ? 0xf0 : 0), 0, PullUp: (byte)(jtag ? 0xb0 : 0), NoPullUp: (byte)(jtag ? 0x40 : 0))];
    }

    /// <summary>ATmega2560: the clock and RESET pins are its own; "The divided system clock can be output on the PE7 pin".</summary>
    public static FusePinSet[] Atmega2560FusePins(int fuses) => [new(0x2E, 0, 0, (byte)(Unprogrammed(fuses, 6) ? 0 : 0x80))];

    // The ATtinies: "Pullup is activated and output driver and digital input are deactivated when the pin is used as
    // the RESET pin"; XTAL1 (and CLKI) "Used for all chip clock sources except internal calibrateble RC oscillator",
    // XTAL2 "all chip clock sources except internal calibrateble RC Oscillator and external clock. When used as a clock
    // pin, the pin can not be used as an I/O pin". The texts do not say DDxn and PORTxn read 0. The internal
    // oscillators (the ATtiny85's PLL runs from the RC oscillator) leave both pins free. The override tables give the
    // RESET pin PUOV 1; the ATtiny24/44/84's give its clock pins PUOV 0 (Table 10-9), the ATtiny25/45/85's no override.
    // The RESET pin's pull-up is forced whenever the pin is RESET. The tables put it under PUOE = RSTDISBL • DWEN (and
    // "+ DEBUGWIRE_ENABLE" on the ATtiny24/44/84), which describes the port's pull-up under debugWIRE; the reset circuit
    // has its own, drawn always in the Reset Logic figure and stated in the text above. Not an error in the table.
    private static FusePinSet[] AttinyFusePins(int fuses, byte xtal1, byte xtal2, byte reset, byte clockOut, bool clockPinsInTable)
    {
        var cksel = fuses & 0x0f;
        var crystal = cksel >= 8 || cksel == 6;
        var clockPins = crystal ? xtal1 | xtal2 : cksel == 0 ? xtal1 : 0;
        var resetPin = Unprogrammed(fuses, 15) ? reset : 0;
        // ATtiny85: "Crystal oscillators (XTAL1, XTAL2) can not be used for clock output on CLKO"
        var output = Unprogrammed(fuses, 6) || (clockPins & clockOut) != 0 ? 0 : clockOut;
        // ATtiny25/45/85 Table 10-4: no override for XTAL1 and XTAL2 at all; the text takes their driver ("can not be used
        // as an I/O pin"), and their digital input and pull-up follow the rest of the row
        if (!clockPinsInTable)
            return [new(0x38, 0, (byte)resetPin, (byte)output, PullUp: (byte)resetPin, Undriven: (byte)clockPins)];
        // ATtiny24/44/84 Table 10-9: EXT_OSC takes driver, pull-up and input (DIEOV "EXT_OSC • PCINT9 • PCIE1", EXT_OSC
        // barred); EXT_CLOCK on XTAL1 takes driver and pull-up and keeps the input (DIEOV "EXT_CLOCK • PWR_DOWN", PWR_DOWN
        // barred: on but in power-down)
        return [new(0x38, 0, (byte)((crystal ? clockPins : 0) | resetPin), (byte)output, PullUp: (byte)resetPin,
            NoPullUp: (byte)clockPins, Undriven: (byte)(crystal ? 0 : clockPins), ClockInput: (byte)(crystal ? 0 : clockPins))];
    }

    /// <summary>ATtiny25/45/85: RESET on PB5, XTAL1/CLKI on PB3, XTAL2 on PB4, CLKO on PB4.</summary>
    public static FusePinSet[] Attiny85FusePins(int fuses) => AttinyFusePins(fuses, 0x08, 0x10, 0x20, 0x10, false);

    /// <summary>ATtiny24/44/84: RESET on PB3, XTAL1/CLKI on PB0, XTAL2 on PB1, CKOUT on PB2.</summary>
    public static FusePinSet[] AttinyX4FusePins(int fuses) => AttinyFusePins(fuses, 0x01, 0x02, 0x08, 0x04, true);

    /// <summary>
    /// ATtiny13A: RESET on PB5 with RSTDISBL (high fuse bit 0) unprogrammed, by its override table (Table 10-4, which
    /// has no entry for CLKI on PB3: an external clock leaves the port alone). It has no clock output.
    /// </summary>
    public static FusePinSet[] Attiny13FusePins(int fuses)
    {
        var reset = (byte)(Unprogrammed(fuses, 8) ? 0x20 : 0);
        // Table 10-4 gives PB5 its pull-up override only with PUOE = RSTDISBL • DWEN, the port's pull-up under
        // debugWIRE; Figure 8-1 (Reset Logic) draws the reset circuit's pull-up always, and that one is forced here
        return [new(0x38, 0, reset, 0, PullUp: reset)];
    }

    public static readonly SelfProgrammingConfig Atmega328PConfig = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0x32,
        Spmcsr = 0x57,
        Mcucr = 0x55,
        Eecr = 0x3f,
        PageBytes = 128,
        BootSizeWords = [2048, 1024, 512, 256],
        LowFuse = 0xff,
        HighFuse = 0xdf,
        ExtendedFuse = 0xfd,
        LockBits = 0xff,
        // Table 28-1: lock bits 7:6 "–"; Table 28-6: extended fuse bits 7:3 "–"
        LockBitBits = 0x3f, ExtendedFuseBits = 0x07,
        SignatureRow = [0x1e, 0x80, 0x95, 0xff, 0x0f],
        StartUpCycles = MegaStartUpCycles,
        ResetTimeOut = Atmega328PResetTimeOut,
        RstdisblBit = 8 + 7,
        // MCUCR bit 6 BODS, bit 5 BODSE ("only available for picoPower devices ATmega48PA/88PA/168PA/328P")
        BodControl = 0x55, Bods = 0x40, Bodse = 0x20,
        // Extended fuse BODLEVEL2:0; Table 10-1, column BOD Disable: power-down, power-save, standby, extended standby;
        // 10.2: "the wake-up time from sleep mode will be approximately 60 µs"
        BodLevelBits = 0x07 << 16,
        BodsSleepModes = [SleepMode.PowerDown, SleepMode.PowerSave, SleepMode.Standby, SleepMode.ExtendedStandby],
        FusePins = Atmega328PFusePins,
        StatePins = Atmega328PStatePins,
        Assr = 0xb6,
        CalibratedOscillator = low => (low & 0x0f) == 2,
        Osccal = 0x66,
        // "The SIGRD and SPMEN bits will auto-clear ... if no LPM instruction is executed within three CPU cycles"
        SignatureReadCycles = 3,
    };

    /// <summary>
    /// ATmega2560: 256-byte pages, boot section of 512 to 4096 words (BOOTSZ), SPM READY at word 0x50,
    /// RAMPZ:Z addressing. Fuses as on an Arduino Mega 2560 (low 0xFF, high 0xD8, extended 0xFD,
    /// lock 0x0F, which reads 0xCF), except BOOTRST, which starts unprogrammed (high 0xD9).
    /// </summary>
    public static readonly SelfProgrammingConfig Atmega2560Config = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0x50,
        Spmcsr = 0x57,
        Mcucr = 0x55,
        Eecr = 0x3f,
        PageBytes = 256,
        BootSizeWords = [4096, 2048, 1024, 512],
        LowFuse = 0xff,
        HighFuse = 0xd9,
        ExtendedFuse = 0xfd,
        LockBits = 0xff,
        // Table 30-1: lock bits 7:6 "–"; Table 30-3: extended fuse bits 7:3 "–"
        LockBitBits = 0x3f, ExtendedFuseBits = 0x07,
        SignatureRow = [0x1e, 0x80, 0x98, 0xff, 0x01],
        StartUpCycles = MegaStartUpCycles,
        ResetTimeOut = Atmega2560ResetTimeOut,
        FusePins = Atmega2560FusePins,
        StatePins = Atmega2560StatePins,
        Assr = 0xb6,
        Jtd = 0x55,
        Ocdr = 0x51,
        CalibratedOscillator = low => (low & 0x0f) == 2,
        Osccal = 0x66,
        // "If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded is still buffered"
        EepromWriteClearsBuffer = false,
        // EERIE: "The EEPROM Ready interrupt generates a constant interrupt when EEPE is cleared", with no exception for SPM
        EepromReadyWaitsForSpm = false,
        // "The SIGRD and SPMEN bits will auto-clear ... if no LPM instruction is executed within three CPU cycles"
        SignatureReadCycles = 3,
    };

    /// <summary>
    /// ATtiny85: 64-byte pages, no boot section and no SPM interrupt; SPM works from anywhere once
    /// SELFPRGEN (extended fuse bit 0) is programmed, and halts the CPU. Fuses of the 8 MHz internal
    /// oscillator setting (low 0xE2, high 0xDF, extended 0xFF: SELFPRGEN unprogrammed).
    /// </summary>
    public static readonly SelfProgrammingConfig Attiny85Config = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0,
        Spmcsr = 0x57,
        Mcucr = 0,
        Eecr = 0x3c,
        PageBytes = 64,
        BootSizeWords = null,
        LowFuse = 0xe2,
        HighFuse = 0xdf,
        ExtendedFuse = 0xff,
        LockBits = 0xff,
        // Table 20-1: lock bits 7:2 "–"; Table 20-3: extended fuse bits 7:1 "–"
        LockBitBits = 0x03, ExtendedFuseBits = 0x01,
        SignatureRow = [0x1e, 0x80, 0x93, 0x80, 0x0b],
        StartUpCycles = AttinyStartUpCycles,
        ResetTimeOut = AttinyResetTimeOut,
        RstdisblBit = 8 + 7,
        // MCUCR bit 7 BODS, bit 2 BODSE (implemented from ATtiny25 revision E, ATtiny45 D, ATtiny85 C, ATtiny24 E,
        // ATtiny44 D and ATtiny84 B on; earlier revisions read zero there)
        FusePins = Attiny85FusePins,
        BodControl = 0x55, Bods = 0x80, Bodse = 0x04,
        // High fuse BODLEVEL2:0; 7.2: BOD disable "in Power-Down sleep mode", and "When the BOD has been disabled, the
        // wake-up time from sleep mode will be the same as that for wakeing up from RESET"
        BodLevelBits = 0x07 << 8,
        BodsWakeUpIsResetTime = true,
        // The PLL clock (0001) multiplies the RC oscillator; 0011 is the same oscillator in ATtiny15 mode
        CalibratedOscillator = low => (low & 0x0f) is 1 or 2 or 3,
        // "The ATtiny15 compatibility mode is selected by writing the code "0011" to the CKSEL fuses"
        Attiny15Mode = low => (low & 0x0f) == 3,
        // "When selected as a system clock source, by programming the CKSEL fuses to '0001'"
        PllSystemClock = low => (low & 0x0f) == 1,
        Osccal = 0x51,
    };

    /// <summary>
    /// ATtiny13/13A: 32-byte pages (iotn13a.h:344), no boot section and no SPM interrupt. SELFPRGEN is
    /// high fuse bit 4 (iotn13a.h:375), CKDIV8 low fuse bit 4 and WDTON low fuse bit 5 (iotn13a.h:364-365).
    /// SPMCSR has no RSIG: "Bits 7:5 ... are reserved bits in the ATtiny13A and always read as zero", so
    /// firmware cannot read the signature row; the row (1E 90 07, iotn13a.h:384-386) still holds the
    /// 9.6 MHz calibration byte OSCCAL is loaded from. Fuses: the factory values (low 0x6A, high 0xFF)
    /// with CKDIV8 unprogrammed (low 0x7A), the 9.6 MHz the preset runs at.
    /// </summary>
    public static readonly SelfProgrammingConfig Attiny13Config = new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0,
        Spmcsr = 0x57,
        Mcucr = 0,
        Eecr = 0x3c,
        PageBytes = 32,
        BootSizeWords = null,
        LowFuse = 0x7a,
        HighFuse = 0xff,
        ExtendedFuse = 0xff,
        LockBits = 0xff,
        // Table 17-1: lock bits 7:2 "–"; Table 17-3: high fuse bits 7:5 "–"
        LockBitBits = 0x03, HighFuseBits = 0x1f,
        // "The calibration data for 4.8 MHz operation is located in the high byte at address 0x01"
        // OSCCAL has seven bits on this part, so the two calibration bytes (9.6 MHz and 4.8 MHz) do too
        SignatureRow = [0x1e, 0x58, 0x90, 0x58, 0x07],
        // An external clock and the three internal oscillators: "6 CK" from power-down for every one
        StartUpCycles = (_, _) => 6,
        ResetTimeOut = Attiny13ResetTimeOut,
        FusePins = Attiny13FusePins,
        RstdisblBit = 8 + 0,
        // BODCR (I/O 0x30): bit 1 BODS, bit 0 BODSE
        BodControl = 0x50, Bods = 0x02, Bodse = 0x01,
        // High fuse BODLEVEL1:0 (bits 2:1); 7.2: BOD disable "in Power-Down sleep mode", wake-up "approximately 60µs"
        BodLevelBits = 0x06 << 8,
        // CKSEL1:0 = 01 and 10: the 4.8 MHz and 9.6 MHz calibrated oscillators
        CalibratedOscillator = low => (low & 0x03) is 1 or 2,
        Osccal = 0x51,
        SpmcsrBits = 0x1f,
        Ckdiv8Bit = 4,
        WdtonBit = 5,
        SelfprgenBit = 8 + 4,
    };

    /// <summary>
    /// ATtiny24: 32-byte pages (iotn24.h:40), signature 1E 91 0B (iotn24.h:85-87). See <see cref="Attiny84Config"/>.
    /// </summary>
    public static readonly SelfProgrammingConfig Attiny24Config = AttinyX4(32, 0x91, 0x0b);

    /// <summary>
    /// ATtiny44: 64-byte pages (iotn44.h:41), signature 1E 92 07 (iotn44.h:85-87). See <see cref="Attiny84Config"/>.
    /// </summary>
    public static readonly SelfProgrammingConfig Attiny44Config = AttinyX4(64, 0x92, 0x07);

    /// <summary>
    /// ATtiny84: 64-byte pages (iotn84.h:41), signature 1E 93 0C (iotn84.h:85-87), no boot section and
    /// no SPM interrupt. As on the ATtiny85, SELFPRGEN is extended fuse bit 0, WDTON high fuse bit 4 and
    /// CKDIV8 low fuse bit 7 (iotn84.h:61-76). Fuses: the factory values (low 0x62, high 0xDF,
    /// extended 0xFF) with CKDIV8 unprogrammed (low 0xE2), the 8 MHz the preset runs at.
    /// </summary>
    public static readonly SelfProgrammingConfig Attiny84Config = AttinyX4(64, 0x93, 0x0c);

    private static SelfProgrammingConfig AttinyX4(int pageBytes, byte signature1, byte signature2) => new SelfProgrammingConfig
    {
        SpmReadyInterrupt = 0,
        Spmcsr = 0x57,
        Mcucr = 0,
        Eecr = 0x3c,
        PageBytes = pageBytes,
        BootSizeWords = null,
        LowFuse = 0xe2,
        HighFuse = 0xdf,
        ExtendedFuse = 0xff,
        LockBits = 0xff,
        // Table 19-1: lock bits 7:2 "–"; Table 19-3: extended fuse bits 7:1 "–"
        LockBitBits = 0x03, ExtendedFuseBits = 0x01,
        // Address 0x03 is "Reserved for internal use" (Device Signature Imprint Table)
        SignatureRow = [0x1e, 0x80, signature1, 0xff, signature2],
        StartUpCycles = AttinyStartUpCycles,
        ResetTimeOut = AttinyResetTimeOut,
        RstdisblBit = 8 + 7,
        // MCUCR bit 7 BODS, bit 2 BODSE (implemented from ATtiny25 revision E, ATtiny45 D, ATtiny85 C, ATtiny24 E,
        // ATtiny44 D and ATtiny84 B on; earlier revisions read zero there)
        FusePins = AttinyX4FusePins,
        BodControl = 0x55, Bods = 0x80, Bodse = 0x04,
        // High fuse BODLEVEL2:0; 7.2: BOD disable "in Power-Down and Stand-By sleep modes", wake-up "approximately 60µs"
        BodLevelBits = 0x07 << 8,
        BodsSleepModes = [SleepMode.PowerDown, SleepMode.Standby],
        CalibratedOscillator = low => (low & 0x0f) == 2,
        Osccal = 0x51,
        // "The RSIG and SPMEN bits will auto-clear after three CPU cycles"
        SignatureReadCycles = 3,
    };

    private readonly Cpu _cpu;
    private readonly SelfProgrammingConfig _config;
    private readonly InterruptConfig? _spmReady;
    private readonly bool _boot;
    private readonly ushort[] _buffer;
    private readonly bool[] _loaded;
    private readonly Action _expireAction;
    private readonly Action _completeAction;
    private readonly Action _ivceAction;
    private ClockEventHandle _expireEvent;
    private ClockEventHandle _completeEvent;
    private ClockEventHandle _ivceEvent;
    private readonly Func<ushort, byte> _readRegister;
    // The JTD value written once, and the end of the four cycles in which a second write of it changes the bit
    private bool _jtdArmed;
    private byte _jtdPending;
    private ulong _jtdWindowEnd;
    // IDRD of OCDR: set by a write, cleared only by a debugger (and a reset)
    private bool _idrd;
    // The end of the four cycles in which BODS can be set, and the clock event that clears it three cycles later
    private ulong _bodsWindowEnd;
    private Action? _clearBodsAction;
    private ClockEventHandle _clearBodsEvent;
    // The SPMCSR command waiting for its SPM or LPM, and the cycle it was written in
    private byte _command;
    private ulong _armedAt;
    private ulong _ivceAt;
    // A page erase, page write or lock bit write in progress (SPMEN stays set until it is done)
    private bool _busy;
    private byte _busyCommand;
    private uint _busyPage;
    private byte _pendingLock;
    private byte _lowFuse;
    private byte _highFuse;
    private byte _extendedFuse;

    /// <summary>The low fuse. Its CKDIV8 bit sets the clock prescaler at once, as a power-on with the new fuses would.</summary>
    public byte LowFuse
    {
        get => _lowFuse;
        set
        {
            var old = Fuses;
            _lowFuse = (byte)(value | ~_config.LowFuseBits);
            ApplyFuses(old);
            ApplyClockSource();
        }
    }

    public byte ExtendedFuse
    {
        get => _extendedFuse;
        set
        {
            var old = Fuses;
            _extendedFuse = (byte)(value | ~_config.ExtendedFuseBits);
            ApplyFuses(old);
        }
    }
    /// <summary>
    /// The lock bits, BLB12:BLB11:BLB02:BLB01:LB2:LB1 in bits 5:0 (0 = programmed). They start unprogrammed,
    /// as on a chip programmed without its boot loader; an Arduino Uno or Mega with Optiboot has 0xCF, which
    /// keeps the application from writing and reading the boot section and disables interrupts in it.
    /// </summary>
    public byte LockBits
    {
        get { return _lockBits; }
        set
        {
            _lockBits = (byte)(value | ~_config.LockBitBits);
            UpdateRedirect();
        }
    }
    private byte _lockBits = 0xff;
    /// <summary>The signature row as LPM reads it after SIGRD, indexed by Z; addresses past its end read 0xFF.</summary>
    public byte[] SignatureRow { get; set; }
    /// <summary>
    /// CPU frequency in Hz, used to convert <see cref="ProgrammingTimeSeconds"/>, and the milliseconds in the
    /// start-up time of a PLL clock, into cycles.
    /// </summary>
    public uint FrequencyHz
    {
        get { return _frequencyHz; }
        set
        {
            _frequencyHz = value;
            if (_config.StartUpCycles != null) _cpu.OscillatorStartUpCycles = _config.StartUpCycles(_lowFuse, OscillatorHz);
            UpdateResetDelay();
        }
    }
    private uint _frequencyHz;

    // The frequency of the clock source, before the prescaler: the start-up times count its cycles
    private uint OscillatorHz => _cpu._clock?.BaseFrequency ?? FrequencyHz;

    /// <summary>The high fuse. On the megas BOOTRST is bit 0 and BOOTSZ1:0 bits 2:1; a new BOOTRST applies from the next reset.</summary>
    public byte HighFuse
    {
        get => _highFuse;
        set
        {
            var old = Fuses;
            _highFuse = (byte)(value | ~_config.HighFuseBits);
            ApplyFuses(old);
            if (_boot && (_cpu.Mmio.Data[_config.Mcucr] & IVSEL) != 0) _cpu._vectorBase = BootStart;
        }
    }

    /// <summary>Word address of the boot section (from BOOTSZ), or 0 on a part without one.</summary>
    public uint BootStart => _boot ? _cpu._flashWords - (uint)_config.BootSizeWords![(_highFuse >> 1) & 3] : 0;

    /// <summary>True when BOOTRST is programmed: a reset starts at <see cref="BootStart"/>.</summary>
    public bool BootReset => _boot && (_highFuse & 1) == 0;

    /// <summary>True while a page erase, page write or lock bit write is in progress.</summary>
    public bool Busy => _busy;

    // A page operation is in progress on a chip whose EE READY interrupt waits for it
    internal bool HoldsEepromReady => _busy && _config.EepromReadyWaitsForSpm;

    // Word address where the NRWW section starts: it is the largest boot section
    private uint NrwwStart => _cpu._flashWords - (uint)_config.BootSizeWords![0];

    private int PageWords => _config.PageBytes / 2;

    // The three fuse bytes as one word, low in bits 7:0, high in 15:8, extended in 23:16
    private int Fuses => _lowFuse | _highFuse << 8 | _extendedFuse << 16;

    private bool Programmed(int fuseBit) => (Fuses >> fuseBit & 1) == 0;

    public SelfProgrammingPeripheral(Cpu cpu, SelfProgrammingConfig config, uint frequencyHz = 16_000_000)
    {
        _cpu = cpu;
        _config = config;
        _readRegister = address => cpu.Mmio.Data[address];
        _boot = config.BootSizeWords != null;
        _frequencyHz = frequencyHz == 0 ? 16_000_000 : frequencyHz;
        _lowFuse = (byte)(config.LowFuse | ~config.LowFuseBits);
        _highFuse = (byte)(config.HighFuse | ~config.HighFuseBits);
        _extendedFuse = (byte)(config.ExtendedFuse | ~config.ExtendedFuseBits);
        LockBits = config.LockBits;
        SignatureRow = (byte[])config.SignatureRow.Clone();
        _buffer = new ushort[PageWords];
        _loaded = new bool[PageWords];
        ClearBuffer();
        if (config.SpmReadyInterrupt != 0)
        {
            // "The SPM ready Interrupt will be executed as long as the SPMEN bit in the SPMCSR Register is cleared."
            _spmReady = new InterruptConfig(
                address: config.SpmReadyInterrupt,
                enableRegister: config.Spmcsr,
                enableMask: SPMIE,
                flagRegister: config.Spmcsr,
                flagMask: SPMEN,
                constant: true,
                inverseFlag: true
            )
            {
                // "SPM/EEPROM Ready" is a wake-up source of idle and ADC noise reduction only (Sleep Modes)
                WakesFromIdleAndAdcOnly = true
            };
        }
        _expireAction = () =>
        {
            _command = 0;
            ClearCommandBits();
            UpdateRedirect();
        };
        _completeAction = Complete;
        _ivceAction = IvceTick;

        cpu._selfProgramming = this;
        cpu.OnPeripheralReset += Reset;
        // Constructing the peripheral models the power-on of the chip; the clock and watchdog start as with every fuse unprogrammed
        if (BootReset) cpu.Pc = BootStart;
        ApplyFuses(0xffffff);
        ApplyClockSource();
        LoadCalibration();

        cpu.Mmio.RegisterWrite(config.Spmcsr, (value, oldValue, _, mask) =>
        {
            value = (byte)((oldValue & ~mask) | (value & mask) & config.SpmcsrBits);
            var data = cpu.Mmio.Data;
            var spmie = _spmReady != null ? value & SPMIE : 0;
            // "an EEPROM write operation will block all software programming to Flash"
            if (_busy || (data[config.Eecr] & EEPE) != 0)
            {
                data[config.Spmcsr] = (byte)((oldValue & ~SPMIE) | spmie);
            }
            else
            {
                // "If the RWWSRE bit is written while the Flash is being loaded, the Flash load operation will abort"
                if ((value & RWWSRE) != 0) ClearBuffer();
                var command = (byte)(value & Commands);
                // SIGRD: "If this bit is written to one at the same time as SPMEN, the next LPM instruction within three
                // clock cycles will read a byte from the signature row", whatever else is written with it
                if ((command & (SIGRD | SPMEN)) == (SIGRD | SPMEN)) command = SIGRD | SPMEN;
                // "Writing any other combination than "10001", "01001", "00101", "00011" or "00001" in the lower five bits
                // will have no effect": SPMIE is stored, and the command armed before, its bits and its expiry stay
                else if (command is not (SPMEN or PGERS | SPMEN or PGWRT | SPMEN or BLBSET | SPMEN or RWWSRE | SPMEN))
                {
                    data[config.Spmcsr] = (byte)((oldValue & ~SPMIE) | spmie);
                    goto ready;
                }
                data[config.Spmcsr] = (byte)((oldValue & RWWSB) | spmie | command);
                _command = command;
                cpu.CancelClockEvent(_expireEvent);
                if (command != 0)
                {
                    _armedAt = cpu.Cycles;
                    // The bits clear on the cycle after the last one at which SPM (or LPM, for SIGRD) still takes them
                    _expireEvent = cpu.ScheduleClockEvent(_expireAction, (command == (SIGRD | SPMEN) ? config.SignatureReadCycles : 4) + 1);
                }
                UpdateRedirect();
            }
            ready:
            if (_spmReady != null)
            {
                if ((data[config.Spmcsr] & SPMEN) != 0) cpu.ClearInterrupt(_spmReady, false);
                else cpu.UpdateInterruptEnable(_spmReady, data[config.Spmcsr]);
            }
            return true;
        });

        if (_boot && config.Mcucr != 0)
        {
            cpu.Mmio.RegisterWrite(config.Mcucr, (value, oldValue, _, mask) =>
            {
                value = (byte)((oldValue & ~mask) | (value & mask));
                var ivsel = oldValue & IVSEL;
                if ((value & IVCE) != 0)
                {
                    // "Interrupts are disabled in the cycle IVCE is set"; IVSEL keeps its value
                    _ivceAt = cpu.Cycles;
                    cpu.CancelClockEvent(_ivceEvent);
                    cpu.HoldInterrupts();
                    _ivceEvent = cpu.ScheduleClockEvent(_ivceAction, 1);
                    cpu.Mmio.Data[config.Mcucr] = (byte)((value & ~IVSEL) | ivsel | IVCE);
                    return true;
                }
                if ((oldValue & IVCE) != 0 && cpu.Cycles <= _ivceAt + 4)
                {
                    // "they remain disabled until after the instruction following the write to IVSEL"
                    ivsel = value & IVSEL;
                    cpu.CancelClockEvent(_ivceEvent);
                    cpu.HoldInterrupts();
                    cpu._vectorBase = ivsel != 0 ? BootStart : 0;
                }
                cpu.Mmio.Data[config.Mcucr] = (byte)((value & ~(IVSEL | IVCE)) | ivsel);
                return true;
            });
        }

        // Registered after the other hooks of MCUCR (PUD, IVSEL and IVCE, the ATtinies' sleep and sense bits), which
        // store their bits: this one runs last and sets BODS and BODSE alone
        if (config.BodControl != 0) cpu.Mmio.RegisterWrite(config.BodControl, WriteBodControl);
        // After the hooks of PUD and of IVSEL and IVCE
        if (config.Jtd != 0) cpu.Mmio.RegisterWrite(config.Jtd, WriteJtd);
        if (config.Ocdr != 0)
        {
            // "When the CPU reads the OCDR Register the 7 LSB will be from the OCDR Register, while the MSB is the IDRD bit"
            cpu.Mmio.RegisterWrite(config.Ocdr, (_, _, _, _) =>
            {
                _idrd = true;
                return false;
            });
            cpu.Mmio.RegisterRead(config.Ocdr, address => (byte)((cpu.Mmio.Data[address] & 0x7f) | (_idrd ? 0x80 : 0)));
        }
        // After the timer's own hook, which stores AS2 and EXCLK
        if (config.Assr != 0) cpu.Mmio.RegisterWrite(config.Assr, (_, _, _, _) =>
        {
            ApplyFusePins();
            return false;
        });
    }

    /// <summary>
    /// Runs the SPM instruction at <c>Cpu.Pc</c>. One that halts the CPU for its page operation keeps the
    /// program counter on itself and runs again until the operation is over (<c>Cpu._haltedUntil</c>).
    /// </summary>
    internal void Spm()
    {
        if (_cpu._haltedUntil != 0)
        {
            if (!_cpu.StayHalted()) Complete();
            return;
        }
        var command = _command;
        // No command written within the last four cycles, or SIGRD ("An SPM instruction ... will have no effect")
        if (command == 0 || command == (SIGRD | SPMEN) || _cpu.Cycles > _armedAt + 4) return;
        // Megas: "the SPM instruction can initiate a programming when executing from the BLS only".
        // ATtinies: "The SPM instruction is disabled by default but it can be enabled by programming the SELFPRGEN fuse".
        if (_boot ? _cpu.Pc < BootStart : !Programmed(_config.SelfprgenBit)) return;
        _cpu.CancelClockEvent(_expireEvent);
        _command = 0;
        var data = _cpu.Mmio.Data;
        // "an EEPROM write operation will block all software programming to Flash": an EEPROM write started after the
        // SPMCSR write refuses the operations that program the flash; a page load and RWWSRE program nothing and go on
        if ((data[_config.Eecr] & EEPE) != 0 && command is (PGERS | SPMEN) or (PGWRT | SPMEN) or (BLBSET | SPMEN))
        {
            ClearCommandBits();
            UpdateRedirect();
            return;
        }
        var z = (uint)_cpu.GetReg16(30);
        if (_cpu._flashWords > 0x8000) z |= (uint)data[Rampz] << 16;
        var word = (z >> 1) % _cpu._flashWords;
        var page = word & ~(uint)(PageWords - 1);
        switch (command)
        {
            case SPMEN:
                // "it is not possible to write more than one time to each address without erasing the temporary buffer"
                var i = (int)(word & (uint)(PageWords - 1));
                if (!_loaded[i])
                {
                    _buffer[i] = _cpu.GetReg16(0);
                    _loaded[i] = true;
                }
                // "the RWWSB bit will automatically be cleared if a page load operation is initiated"
                UnblockRww();
                ClearCommandBits();
                break;
            case PGERS | SPMEN:
            case PGWRT | SPMEN:
                // BLB01 / BLB11 programmed: "SPM is not allowed to write to the Application / Boot Loader section"
                var bootPage = _boot && page >= BootStart;
                if (_boot && (LockBits & (bootPage ? 0x10 : 0x04)) == 0)
                {
                    ClearCommandBits();
                    break;
                }
                Start(command, page);
                break;
            case BLBSET | SPMEN:
                // ATtinies: RFLB only reads; there are no boot lock bits to set
                if (!_boot)
                {
                    ClearCommandBits();
                    break;
                }
                // "If bits 5...0 in R0 are cleared (zero), the corresponding Lock bit will be programmed"
                _pendingLock = (byte)(LockBits & (data[0] | 0xc0));
                Start(command, 0);
                break;
            case RWWSRE | SPMEN:
                // The buffer was cleared when RWWSRE (CTPB) was written
                UnblockRww();
                ClearCommandBits();
                break;
        }
        UpdateRedirect();
    }

    /// <summary>The byte LPM/ELPM loads while <c>Cpu._lpmRedirect</c> is set.</summary>
    internal byte ReadProgramByte(uint address)
    {
        var command = _command;
        if ((command == (SIGRD | SPMEN) || command == (BLBSET | SPMEN)) && _cpu.Cycles <= _armedAt + 3)
        {
            // "The SIGRD and SPMEN bits will auto-clear upon completion of reading"
            _cpu.CancelClockEvent(_expireEvent);
            _command = 0;
            ClearCommandBits();
            UpdateRedirect();
            var z = (int)(address & 0xffff);
            if (command == (SIGRD | SPMEN)) return z < SignatureRow.Length ? SignatureRow[z] : (byte)0xff;
            // Z = 0x0000 low fuse, 0x0001 lock bits, 0x0002 extended fuse, 0x0003 high fuse
            return (z & 3) switch { 0 => LowFuse, 1 => LockBits, 2 => ExtendedFuse, _ => _highFuse };
        }
        // The bits of the pointer beyond the flash are ignored: the sections are those of the byte that is read
        address %= _cpu._flashWords * 2;
        // "the RWW section cannot be accessed" while RWWSB is set: the datasheet leaves the result undefined
        if ((_cpu.Mmio.Data[_config.Spmcsr] & RWWSB) != 0 && address >> 1 < NrwwStart)
            return 0xff;
        if (LpmLocked)
        {
            // BLB12: "LPM executing from the Application section is not allowed to read from the Boot Loader
            // section"; BLB02: "LPM executing from the Boot Loader section is not allowed to read from the
            // Application section". No datasheet says what such a read returns; 0xFF is what the one report
            // found gives, and what a section that cannot be read gives above.
            var bootByte = address >> 1 >= BootStart;
            var bootCode = _cpu.Pc >= BootStart;
            if (bootByte && !bootCode && (_lockBits & 0x20) == 0 || !bootByte && bootCode && (_lockBits & 0x08) == 0)
                return 0xff;
        }
        return _cpu.ReadProgramByte(address);
    }

    /// <summary>
    /// True when the boot lock bits disable interrupts while the CPU executes at word address <paramref name="pc"/>:
    /// "If Interrupt Vectors are placed in the Boot Loader section and Boot Lock bit BLB02 is programmed, interrupts
    /// are disabled while executing from the Application section. If Interrupt Vectors are placed in the Application
    /// section and Boot Lock bit BLB12 is programed, interrupts are disabled while executing from the Boot Loader section."
    /// </summary>
    public bool InterruptsDisabledAt(uint pc)
    {
        if (!_boot) return false;
        var vectorsInBoot = (_cpu.Mmio.Data[_config.Mcucr] & IVSEL) != 0;
        return pc >= BootStart ? !vectorsInBoot && (LockBits & 0x20) == 0 : vectorsInBoot && (LockBits & 0x08) == 0;
    }

    // The pins the fuses take: the bits that read 0 masked in PINx, DDRx and PORTx (PINx = PORTx - 2, DDRx = PORTx - 1 on
    // every chip here), the rest handed to the port. The ports are mounted before this peripheral.
    private void ApplyFusePins()
    {
        if (_config.FusePins == null && _config.StatePins == null) return;
        // The fuses' pins and those registers take (AS2), merged per port
        Span<FusePinSet> sets = stackalloc FusePinSet[4];
        var count = 0;
        foreach (var set in _config.FusePins?.Invoke(Fuses) ?? []) Merge(sets, ref count, set);
        foreach (var set in _config.StatePins?.Invoke(Fuses, _readRegister) ?? []) Merge(sets, ref count, set);
        var mmio = _cpu.Mmio;
        foreach (var set in sets[..count])
        {
            mmio.SetTakenBits((ushort)(set.Port - 2), set.ReadZero);
            mmio.SetTakenBits((ushort)(set.Port - 1), set.ReadZero);
            mmio.SetTakenBits(set.Port, set.ReadZero);
            if (_cpu.GpioByPort.TryGetValue(set.Port, out var port))
                port.TakePins(set.Disconnected, set.ClockOut, set.PullUp, set.NoPullUp, set.Undriven, set.ClockInput);
        }
    }

    private static void Merge(Span<FusePinSet> sets, ref int count, FusePinSet set)
    {
        for (var i = 0; i < count; i++)
        {
            if (sets[i].Port != set.Port) continue;
            sets[i] = new(set.Port, (byte)(sets[i].ReadZero | set.ReadZero), (byte)(sets[i].Disconnected | set.Disconnected),
                (byte)(sets[i].ClockOut | set.ClockOut), (byte)(sets[i].PullUp | set.PullUp), (byte)(sets[i].NoPullUp | set.NoPullUp),
                (byte)(sets[i].Undriven | set.Undriven), (byte)(sets[i].ClockInput | set.ClockInput));
            return;
        }
        sets[count++] = set;
    }

    // The watchdog oscillator the delay is timed from, at the frequency the watchdog model uses
    const uint WatchdogOscillatorHz = 128_000;

    // CPU cycles of the hold: the clock source cycles divided as CLKPR is after a reset, and tTOUT on the watchdog oscillator
    private void UpdateResetDelay()
    {
        if (_config.ResetTimeOut == null) return;
        var (ck, wdt) = _config.ResetTimeOut(_lowFuse, _config.RstdisblBit >= 0 && Programmed(_config.RstdisblBit));
        var clock = _cpu._clock;
        // In the ATtiny15 compatibility mode CKDIV8 "has no effect on the system clock"
        var divider = clock is { Ckdiv8: true, PrescalerDisabled: false } ? 8 : 1;
        var hz = clock?.ResetFrequency ?? FrequencyHz;
        _cpu.ResetDelayCycles = (ck + divider - 1) / divider + (int)((ulong)wdt * hz / WatchdogOscillatorHz);
    }

    // Hands CKDIV8 and WDTON to the clock and the watchdog when their fuse bit differs from old
    private void ApplyFuses(int old)
    {
        var changed = old ^ Fuses;
        if (_cpu._clock != null && (changed >> _config.Ckdiv8Bit & 1) != 0)
            _cpu._clock.Ckdiv8 = Programmed(_config.Ckdiv8Bit);
        if (_cpu._watchdog != null && (changed >> _config.WdtonBit & 1) != 0)
            _cpu._watchdog.AlwaysOn = Programmed(_config.WdtonBit);
        UpdateResetDelay();
        ApplyFusePins();
    }

    // What CKSEL and SUT in the low fuse decide beyond the frequency, which the board gives
    private void ApplyClockSource()
    {
        // "The start-up time is defined by the SUT and CKSEL Fuses" (Sleep Modes, Power-down)
        if (_config.StartUpCycles != null) _cpu.OscillatorStartUpCycles = _config.StartUpCycles(_lowFuse, OscillatorHz);
        // OSCCAL moves the clock only where the calibrated RC oscillator is the clock source
        if (_config.CalibratedOscillator != null && _cpu._clock != null)
            _cpu._clock.InternalOscillator = _config.CalibratedOscillator(_lowFuse);
        var attiny15 = _config.Attiny15Mode?.Invoke(_lowFuse) ?? false;
        if (_cpu._clock != null && _config.Attiny15Mode != null) _cpu._clock.PrescalerDisabled = attiny15;
        // After the prescaler rule of the ATtiny15 mode, which the time-out depends on
        UpdateResetDelay();
        var pll = _config.PllSystemClock?.Invoke(_lowFuse) ?? false;
        if (pll != PllSystemClock)
        {
            PllSystemClock = pll;
            PllSystemClockChanged?.Invoke(pll);
        }
        if (attiny15 == Attiny15Mode) return;
        Attiny15Mode = attiny15;
        Attiny15ModeChanged?.Invoke(attiny15);
    }

    /// <summary>The ATtiny85's low fuse selects the PLL as the system clock (CKSEL = 0001), which PLLCSR shows.</summary>
    public bool PllSystemClock { get; private set; }

    /// <summary>Raised when the low fuse selects the PLL as the system clock or another clock source.</summary>
    public event Action<bool>? PllSystemClockChanged;

    /// <summary>
    /// The ATtiny85's low fuse selects the ATtiny15 compatibility mode (CKSEL = 0011): the clock prescaler is
    /// disabled and Timer/Counter1 takes the ATtiny15's prescaler, which <see cref="Attiny15ModeChanged"/> tells it.
    /// </summary>
    public bool Attiny15Mode { get; private set; }

    /// <summary>Raised when the low fuse enters or leaves the ATtiny15 compatibility mode.</summary>
    public event Action<bool>? Attiny15ModeChanged;

    // "During reset, this byte is automatically written into the OSCCAL Register"; the clock model does not read OSCCAL
    private void LoadCalibration()
    {
        // ATtiny85: "In ATtiny15 compatibility mode the calibration data for 6.4 MHz operation is used instead",
        // the byte at address 0x03 of the signature row
        var index = Attiny15Mode ? 3 : 1;
        if (_config.Osccal == 0 || SignatureRow.Length <= index) return;
        _cpu.Mmio.Data[_config.Osccal] = SignatureRow[index];
        // The clock model takes the same byte as the value at which the oscillator is on its frequency
        if (_cpu._clock != null) _cpu._clock.OscillatorCalibration = SignatureRow[index];
    }

    private void Start(byte command, uint page)
    {
        _busy = true;
        if (_config.EepromReadyWaitsForSpm) _cpu._eeprom?.SelfProgrammingStarted();
        _busyCommand = command;
        _busyPage = page;
        // "The calibrated RC Oscillator is used to time Flash accesses": the operation lasts longer as OSCCAL slows it
        var duration = (int)Math.Max(1, Math.Round(FrequencyHz * ProgrammingTimeSeconds / (_cpu._clock?.RcOscillatorFactor ?? 1)));
        // "When erasing or writing a page located inside the NRWW section, the CPU is halted during the entire operation"
        // (ATtinies: "The CPU is halted during the Page Erase operation"). Lock bits: "the entire Flash can be read".
        // The oscillator and the peripherals keep running: the time passes with the SPM still executing.
        if (command != (BLBSET | SPMEN) && (!_boot || page >= NrwwStart))
        {
            _cpu._haltedUntil = _cpu.Cycles + (ulong)duration;
            _cpu.StayHalted();
            return;
        }
        // SPMEN and the command bit stay set until the operation is done
        if (command != (BLBSET | SPMEN)) BlockRww();
        _completeEvent = _cpu.ScheduleClockEvent(_completeAction, duration);
    }

    // "When the RWWSB bit is set, the RWW section cannot be accessed": the fetch reads there what an LPM reads, 0xFF
    // (the datasheet only says that "the software might end up in an unknown state"). The decoders read the flash
    // array directly, so the section is blanked in it and its contents wait in _rwwShadow.
    private ushort[]? _rwwShadow;
    private bool _rwwBlocked;

    private void BlockRww()
    {
        _cpu.Mmio.Data[_config.Spmcsr] |= RWWSB;
        if (_rwwBlocked) return;
        _rwwBlocked = true;
        var rww = _cpu.ProgramMemory.AsSpan(0, (int)NrwwStart);
        _rwwShadow ??= new ushort[rww.Length];
        rww.CopyTo(_rwwShadow);
        rww.Fill(0xffff);
    }

    // A host that writes the flash acts as a programmer does: the section is readable again, with its contents
    internal void HostWritesFlash()
    {
        // A page operation in flight lands before the host's write, not over it
        Complete();
        if (!_rwwBlocked) return;
        UnblockRww();
        UpdateRedirect();
    }

    private void UnblockRww()
    {
        _cpu.Mmio.Data[_config.Spmcsr] &= unchecked((byte)~RWWSB);
        if (!_rwwBlocked) return;
        _rwwBlocked = false;
        _rwwShadow!.CopyTo(_cpu.ProgramMemory, 0);
    }

    // The host took the CPU off the SPM it was halted on: the operation ends now
    internal void EndHalt() => Complete();

    private void Complete()
    {
        if (!_busy) return;
        _busy = false;
        if (_config.EepromReadyWaitsForSpm) _cpu._eeprom?.SelfProgrammingEnded();
        // Ended early (a reset, a host that writes the flash): its own event must not end the next operation
        _cpu.CancelClockEvent(_completeEvent);
        var flash = _rwwBlocked && _busyPage < NrwwStart ? _rwwShadow! : _cpu.ProgramMemory;
        switch (_busyCommand)
        {
            case PGERS | SPMEN:
                Array.Fill(flash, (ushort)0xffff, (int)_busyPage, PageWords);
                break;
            case PGWRT | SPMEN:
                // Programming can only clear bits, so a page that was not erased gets the AND of both
                for (var i = 0; i < PageWords; i++) flash[_busyPage + i] &= _buffer[i];
                // "The temporary buffer will auto-erase after a Page Write operation"
                ClearBuffer();
                break;
            case BLBSET | SPMEN:
                LockBits = _pendingLock;
                break;
        }
        ClearCommandBits();
        UpdateRedirect();
    }

    // Clears SPMEN and the command bits (RWWSB and SPMIE stay), which raises the SPM ready interrupt if enabled
    private void ClearCommandBits()
    {
        _cpu.Mmio.Data[_config.Spmcsr] &= RWWSB | SPMIE;
        if (_spmReady != null) _cpu.SetInterruptFlag(_spmReady);
    }

    // BLB12 or BLB02 programmed on a part with a boot section: every LPM is looked at
    private bool LpmLocked => _boot && (_lockBits & 0x28) != 0x28;

    private void UpdateRedirect()
    {
        _cpu._lpmRedirect = _command is (SIGRD | SPMEN) or (BLBSET | SPMEN) ||
                            (_cpu.Mmio.Data[_config.Spmcsr] & RWWSB) != 0 || LpmLocked;
    }

    // "If the EEPROM is written in the middle of an SPM Page Load operation, all data loaded will be lost", or on the
    // ATmega2560 "is still buffered"
    internal void EepromWriteStarted()
    {
        if (_config.EepromWriteClearsBuffer) ClearBuffer();
    }

    private void ClearBuffer()
    {
        Array.Fill(_buffer, (ushort)0xffff);
        Array.Clear(_loaded);
    }

    // "To disable BOD in relevant sleep modes, both BODS and BODSE must first be set to one. Then, to set the BODS bit,
    // BODS must be set to one and BODSE must be set to zero within four clock cycles. ... The BODS bit is automatically
    // cleared after three clock cycles." BODSE takes what is written; BODS is only set by the sequence, and a zero clears it.
    private bool WriteBodControl(byte value, byte oldValue, ushort address, byte mask)
    {
        value = (byte)((oldValue & ~mask) | (value & mask));
        var bods = _config.Bods;
        var bodse = _config.Bodse;
        int bits;
        if ((value & bods) != 0 && (value & bodse) != 0)
        {
            // "within four clock cycles": a write in the fourth cycle after this one is taken
            _bodsWindowEnd = _cpu.Cycles + 5;
            bits = (oldValue & bods) | bodse;
        }
        else if ((value & bods) != 0 && _cpu.Cycles < _bodsWindowEnd)
        {
            _bodsWindowEnd = 0;
            bits = bods;
            _cpu.CancelClockEvent(_clearBodsEvent);
            _clearBodsAction ??= () => _cpu.Mmio.Data[_config.BodControl] &= (byte)~_config.Bods;
            // "automatically cleared after three clock cycles": it reads one through the third cycle after the write
            _clearBodsEvent = _cpu.ScheduleClockEvent(_clearBodsAction, 4);
        }
        else
        {
            bits = (oldValue & value & bods) | (value & bodse);
        }
        var data = _cpu.Mmio.Data;
        data[address] = (byte)((data[address] & ~(bods | bodse)) | bits);
        return true;
    }

    /// <summary>
    /// The sleep that begins now turns the brown-out detector off: BODS is active, the BODLEVEL fuses enable the detector
    /// ("When the Brown-out Detector (BOD) is enabled by BODLEVEL fuses") and the mode is one where BODS acts.
    /// </summary>
    internal bool BodOffInSleep(SleepMode mode) =>
        _config.BodControl != 0 && (_cpu.Mmio.Data[_config.BodControl] & _config.Bods) != 0
        && (Fuses & _config.BodLevelBits) != _config.BodLevelBits && Array.IndexOf(_config.BodsSleepModes, mode) >= 0;

    /// <summary>
    /// The wake-up time, in CPU cycles, after a sleep with the detector off, given the one with it on: the time of a reset
    /// on the ATtiny25/45/85 ("the wake-up time from sleep mode will be the same as that for wakeing up from RESET"), else
    /// "approximately 60 µs", taken as 60 µs, or the start-up time where that is longer: the detector settles while the
    /// oscillator starts.
    /// </summary>
    internal ulong BodOffWakeUp(ulong startUp)
    {
        if (_config.BodsWakeUpIsResetTime) return Math.Max(startUp, (ulong)Math.Max(0, _cpu.ResetDelayCycles));
        var hz = _cpu._clock?.Frequency ?? FrequencyHz;
        return Math.Max(startUp, (ulong)Math.Ceiling(_config.BodsWakeUpSeconds * hz));
    }

    // "The application software must write this bit to the desired value twice within four cycles to change its value"
    private bool WriteJtd(byte value, byte oldValue, ushort address, byte mask)
    {
        const byte jtd = 0x80;
        var desired = (byte)(((oldValue & ~mask) | (value & mask)) & jtd);
        var current = (byte)(oldValue & jtd);
        var next = current;
        if (desired == current) _jtdArmed = false;
        else if (_jtdArmed && _jtdPending == desired && _cpu.Cycles < _jtdWindowEnd)
        {
            next = desired;
            _jtdArmed = false;
        }
        else
        {
            _jtdArmed = true;
            _jtdPending = desired;
            // "twice within four cycles": the second write may come in the fourth cycle after the first
            _jtdWindowEnd = _cpu.Cycles + 5;
        }
        var data = _cpu.Mmio.Data;
        data[address] = (byte)((data[address] & ~jtd) | next);
        if (next != current) ApplyFusePins();
        return true;
    }

    // Holds interrupts each cycle until IVCE clears: "If IVSEL is not written, interrupts remain disabled for four cycles"
    private void IvceTick()
    {
        // "IVCE is cleared by hardware four cycles after it is written": it is set through the fourth cycle after the write,
        // in which an IVSEL write is still taken, and interrupts stay held until it clears
        if (_cpu.Cycles >= _ivceAt + 5)
        {
            _cpu.Mmio.Data[_config.Mcucr] &= unchecked((byte)~IVCE);
            return;
        }
        _cpu.HoldInterrupts();
        _ivceEvent = _cpu.ScheduleClockEvent(_ivceAction, 1);
    }

    private void Reset()
    {
        // "If a reset occurs while a write operation is in progress, the write operation will be completed"
        Complete();
        UnblockRww();
        _command = 0;
        // The temporary buffer "is also erased after a system reset"
        ClearBuffer();
        UpdateRedirect();
        // MCUCR (IVSEL) and SPMCSR were zeroed by Cpu.Reset
        _cpu._vectorBase = 0;
        if (BootReset) _cpu.Pc = BootStart;
        LoadCalibration();
        _bodsWindowEnd = 0;
        // Read by Cpu.Reset once the handlers have run: the fuses and the clock as they are at this reset
        UpdateResetDelay();
        // ASSR and MCUCR (JTD) read zero again
        _jtdArmed = false;
        _idrd = false;
        ApplyFusePins();
    }
}

public class SelfProgrammingConfig
{
    /// <summary>Word address of the SPM READY vector; 0 on a part without one.</summary>
    public byte SpmReadyInterrupt { get; set; }
    public ushort Spmcsr { get; set; }
    /// <summary>Data address of MCUCR, which holds IVSEL and IVCE; 0 on a part without a boot section.</summary>
    public ushort Mcucr { get; set; }
    /// <summary>Data address of EECR: SPMCSR writes are ignored while its EEPE is set.</summary>
    public ushort Eecr { get; set; }
    public int PageBytes { get; set; }
    /// <summary>Boot section size in words for BOOTSZ1:0 = 00, 01, 10, 11; null on a part without a boot section.</summary>
    public int[]? BootSizeWords { get; set; }
    public byte LowFuse { get; set; }
    public byte HighFuse { get; set; }
    public byte ExtendedFuse { get; set; }
    public byte LockBits { get; set; }
    // The bits each byte has, from the chip's fuse and lock bit tables; the others are "–" with the default value
    // "1 (unprogrammed)", and read as one whatever is stored
    /// <summary>The bits of the low fuse byte that exist; the others read as one.</summary>
    public byte LowFuseBits { get; set; } = 0xff;
    /// <summary>The bits of the high fuse byte that exist; the others read as one.</summary>
    public byte HighFuseBits { get; set; } = 0xff;
    /// <summary>The bits of the extended fuse byte that exist; the others read as one.</summary>
    public byte ExtendedFuseBits { get; set; } = 0xff;
    /// <summary>The bits of the lock bit byte that exist; the others read as one.</summary>
    public byte LockBitBits { get; set; } = 0xff;
    public byte[] SignatureRow { get; set; } = [];
    /// <summary>Data address of OSCCAL, which a reset loads with <c>SignatureRow[1]</c> (<c>SignatureRow[3]</c> in the ATtiny85's ATtiny15 compatibility mode); 0 for none.</summary>
    public ushort Osccal { get; set; }
    /// <summary>The SPMCSR bits the chip has; the others are reserved and read as zero.</summary>
    public byte SpmcsrBits { get; set; } = 0xff;
    /// <summary>
    /// An EEPROM write empties the page buffer: "If the EEPROM is written in the middle of an SPM Page Load operation,
    /// all data loaded will be lost" (ATmega328P, ATtiny25/45/85, ATtiny24/44/84, ATtiny13A). False on the ATmega2560,
    /// where "all data loaded is still buffered". True by default.
    /// </summary>
    public bool EepromWriteClearsBuffer { get; set; } = true;
    /// <summary>
    /// The EE READY interrupt waits for a page operation (erase, write or lock bit write) to end: "The interrupt will
    /// not be generated during EEPROM write or SPM" (ATmega328P, EERIE), "when Non-volatile memory is ready for
    /// programming" (ATtinies). False on the ATmega2560, whose EERIE says only "The EEPROM Ready interrupt generates a
    /// constant interrupt when EEPE is cleared". True by default.
    /// </summary>
    public bool EepromReadyWaitsForSpm { get; set; } = true;
    /// <summary>
    /// The cycles SIGRD (RSIG on the ATtinies) and SPMEN stay set when no LPM reads the signature row: three where
    /// the datasheet says so (ATmega328P, ATmega2560, ATtiny24/44/84), else four, the SPMEN rule ("The SPMEN bit
    /// will auto-clear ... if no SPM instruction is executed within four clock cycles"), which the ATtiny25/45/85 states alone.
    /// </summary>
    public int SignatureReadCycles { get; set; } = 4;
    // Fuse bit positions in the fuse word: low fuse bits 0-7, high fuse 8-15, extended fuse 16-23
    /// <summary>Position of CKDIV8 in the fuse word (low fuse bit 7 on all but the ATtiny13).</summary>
    public int Ckdiv8Bit { get; set; } = 7;
    /// <summary>
    /// The start-up time from power-down, in cycles of the clock source (CK), that the clock fuses select: the low
    /// fuse and the frequency of the clock source in Hz (before the prescaler) go in. It sets <see cref="Cpu.OscillatorStartUpCycles"/> whenever the low fuse is
    /// set. Null leaves that value to the board.
    /// </summary>
    public Func<byte, uint, int>? StartUpCycles { get; set; }
    /// <summary>
    /// The delay of a reset that the low fuse selects, with RSTDISBL programmed or not: clock source cycles (the
    /// start-up time and the 14 CK) and watchdog oscillator cycles (tTOUT). It sets <see cref="Cpu.ResetDelayCycles"/>.
    /// Null leaves that value to the board.
    /// </summary>
    public Func<byte, bool, (int Ck, int Wdt)>? ResetTimeOut { get; set; }
    /// <summary>Position of RSTDISBL in the fuse word, -1 on a part without it.</summary>
    public int RstdisblBit { get; set; } = -1;
    /// <summary>
    /// The port pins the fuses take, from the fuse word (low fuse in bits 7:0, high in 15:8, extended in 23:16): an
    /// entry for every port the chip's fuses can touch, whatever they hold now. Null leaves the ports alone.
    /// </summary>
    public Func<int, FusePinSet[]>? FusePins { get; set; }
    /// <summary>
    /// The port pins that registers take, from the fuse word and a reader of the data space: Timer/Counter2's oscillator
    /// pins with AS2 set in ASSR, and on the ATmega2560 the JTAG pins, with an entry for every port they can touch whatever
    /// they hold now. Merged with <see cref="FusePins"/>; looked at again
    /// whenever <see cref="Assr"/> or JTD is written and at a reset.
    /// </summary>
    public Func<int, Func<ushort, byte>, FusePinSet[]>? StatePins { get; set; }
    /// <summary>Data address of ASSR, whose AS2 and EXCLK <see cref="StatePins"/> reads; 0 for none.</summary>
    public ushort Assr { get; set; }
    /// <summary>Data address of MCUCR on a part with JTD in its bit 7 (the ATmega2560); 0 for none.</summary>
    public ushort Jtd { get; set; }
    /// <summary>Data address of the On-chip Debug Register (the ATmega2560's OCDR); 0 for none.</summary>
    public ushort Ocdr { get; set; }
    /// <summary>Data address of the register with BODS and BODSE (MCUCR, or BODCR on the ATtiny13A); 0 on a part without BOD disable.</summary>
    public ushort BodControl { get; set; }
    /// <summary>The BODS bit of <see cref="BodControl"/>.</summary>
    public byte Bods { get; set; }
    /// <summary>The BODLEVEL bits in the fuse word (low fuse bits 0-7, high 8-15, extended 16-23): all ones disable the detector.</summary>
    public int BodLevelBits { get; set; }
    /// <summary>The sleep modes in which BODS turns the detector off.</summary>
    public SleepMode[] BodsSleepModes { get; set; } = [SleepMode.PowerDown];
    /// <summary>The wake-up time after a sleep with the detector off: "approximately 60 µs" on the chips that give it.</summary>
    public double BodsWakeUpSeconds { get; set; } = 60e-6;
    /// <summary>The wake-up after a sleep with the detector off takes the time of a reset (ATtiny25/45/85).</summary>
    public bool BodsWakeUpIsResetTime { get; set; }
    /// <summary>The BODSE bit of <see cref="BodControl"/>.</summary>
    public byte Bodse { get; set; }
    /// <summary>
    /// Whether the low fuse selects the calibrated RC oscillator (or a clock derived from it) as the clock
    /// source, which is where OSCCAL moves the CPU clock. It sets <see cref="ClockPeripheral.InternalOscillator"/>
    /// whenever the low fuse is set. Null leaves that to the board.
    /// </summary>
    public Func<byte, bool>? CalibratedOscillator { get; set; }
    /// <summary>Whether the low fuse selects the ATtiny15 compatibility mode of the ATtiny25/45/85; null on other chips.</summary>
    public Func<byte, bool>? Attiny15Mode { get; set; }
    /// <summary>Whether the low fuse selects the PLL as the system clock of the ATtiny25/45/85; null on other chips.</summary>
    public Func<byte, bool>? PllSystemClock { get; set; }
    /// <summary>Position of WDTON in the fuse word (high fuse bit 4 on all but the ATtiny13).</summary>
    public int WdtonBit { get; set; } = 8 + 4;
    /// <summary>Position of SELFPRGEN in the fuse word, used on parts without a boot section (extended fuse bit 0 on the ATtiny85).</summary>
    public int SelfprgenBit { get; set; } = 16;
}

/// <summary>
/// The pins of one port that the fuses take: <see cref="ReadZero"/> read 0 in PINx, DDRx and PORTx and ignore writes (the
/// megas' clock and RESET pins); <see cref="Disconnected"/> are not driven and read 0 in PINx while DDRx and PORTx keep
/// what is written (the ATtinies'); <see cref="ClockOut"/> is the clock output: "The divided system clock will be output
/// if the CKOUT Fuse is programmed, regardless of the PORTB0 and DDB0 settings". DDRx and PORTx keep what is written; the
/// pin is an output the port does not set. Its two edges per CPU cycle cannot be shown: the pin stays low, which is
/// what PINx reads. "The signal value is latched when the system clock goes low" (Reading the Pin Value), the moment a
/// clock in phase with it falls, so the synchroniser figure does not settle the level; low is a choice.
/// </summary>
/// <param name="Port">Data address of PORTx.</param>
/// <param name="PullUp">Pins whose pull-up the override turns on whatever PORTx and PUD say (PUOE 1, PUOV 1): the RESET pins.</param>
/// <param name="NoPullUp">Pins whose pull-up the override turns off (PUOE 1, PUOV 0).</param>
/// <param name="Undriven">Pins whose driver is taken (DDOE 1, DDOV 0) while their digital input stays on: an external clock input.</param>
public readonly record struct FusePinSet(ushort Port, byte ReadZero, byte Disconnected, byte ClockOut, byte PullUp = 0, byte NoPullUp = 0,
    byte Undriven = 0, byte ClockInput = 0);
