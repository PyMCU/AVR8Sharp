using System.Text;
using AVR8Sharp.Core;
using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Fifth audit, recheck of the ledger lines carried over unchanged: the ADC of the ATmega328P (chapter 24) and the
/// ATmega2560 (chapter 26), with firmware. The ADC's registers sit above 0x5F, so the writes are by STS and the reads
/// by LDS, both of which make their access in their second cycle; a write in cycle W lands at the start of W + 1. The
/// first instruction runs in cycle 0.
/// </summary>
[TestFixture]
public class Audit5RecheckAdcAMegaTests
{
    const int ADCL = 0x78, ADCH = 0x79, ADCSRA = 0x7a, ADMUX = 0x7c, CLKPR = 0x61;
    const int ADEN = 0x80, ADSC = 0x40, ADIF = 0x10;
    const int REFS0 = 0x40, ADLAR = 0x20;
    const int Read = 24;

    private sealed class Firmware
    {
        private readonly StringBuilder _asm = new();
        private int _cycle;
        private int _next = 16;

        public int Reg(int value)
        {
            var r = _next++;
            _asm.Append($"ldi r{r}, 0x{value & 0xff:X2}\n");
            _cycle++;
            return r;
        }

        private Firmware At(int access, string instruction, int length, int accessIndex)
        {
            var start = access - accessIndex;
            Assert.That(start, Is.GreaterThanOrEqualTo(_cycle), $"{instruction} with its access in {access} overlaps the one before");
            for (; _cycle < start; _cycle++) _asm.Append("nop\n");
            _asm.Append(instruction).Append('\n');
            _cycle = start + length;
            return this;
        }

        public Firmware Sts(int access, int address, int reg) => At(access, $"sts 0x{address:X2}, r{reg}", 2, 1);
        public Firmware Lds(int access, int address) => At(access, $"lds r{Read}, 0x{address:X2}", 2, 1);
        public string Source => _asm + "break\n";
    }

    private static (AvrTestSimulation Board, List<ulong> Sampled, List<int> Channels) Execute(string chip, Action<Firmware> build, int cycles)
    {
        AvrTestSimulation board;
        AdcPeripheral adc;
        if (chip == "m328") { var uno = new ArduinoUnoSimulation(); board = uno; adc = uno.Adc; }
        else { var mega = new ArduinoMegaSimulation(); board = mega; adc = mega.Adc; }
        var sampled = new List<ulong>();
        var channels = new List<int>();
        adc.ChannelValues[0] = 1.0; // 205 = 0x0CD against 5 V
        adc.ChannelValues[1] = 3.0; // 614 = 0x266
        adc.ReadChannelVolts = channel => { sampled.Add(board.Cpu.EventCycle); channels.Add(channel); return adc.ChannelValues[channel]; };
        var firmware = new Firmware();
        build(firmware);
        board.WithAsm(firmware.Source);
        Assert.That(board.Cpu.Cycles, Is.Zero, "the program starts in cycle 0");
        board.RunCycles(cycles);
        return (board, sampled, channels);
    }

    private static int Result(AvrTestSimulation board) => board.Cpu.Mmio.Data[ADCL] | board.Cpu.Mmio.Data[ADCH] << 8;

    // ---- Table 24-5, the rows the earlier passes pinned with a host's write only ----

    private static IEnumerable<TestCaseData> PrescalerRows()
    {
        foreach (var (adps, factor) in new[] { (0, 2), (2, 4), (4, 16), (5, 32), (6, 64) })
        foreach (var offset in new[] { -1, 0, 1 })
            yield return new TestCaseData(adps, factor, offset)
                .SetName($"Prescaler_Row(ADPS {Convert.ToString(adps, 2).PadLeft(3, '0')}, factor {factor}, read at {(offset < 0 ? "the cycle before" : offset == 0 ? "the cycle of" : "the cycle after")})");
    }

    [TestCaseSource(nameof(PrescalerRows))]
    [Description("ATmega328P Table 24-5 ADC Prescaler Selections: ADPS 000 2, 010 4, 100 16, 101 32, 110 64; 24.4 \"The prescaler starts counting from the moment the ADC is switched on by setting the ADEN bit\", \"The first conversion after the ADC is switched on ... takes 25 ADC clock cycles\"; the ADC clock rises half a period after the prescaler's reset (Figure 24-6, Table 24-1)")]
    public void Prescaler_Row(int adps, int factor, int offset)
    {
        // ADEN | ADSC by STS in cycle 10 lands at 11; the first edge comes factor / 2 later, the completion 25 clocks after it
        const int landing = 11;
        var start = landing + factor / 2;
        var complete = start + 25 * factor;
        var run = Execute("m328", f =>
        {
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | adps);
            f.Sts(5, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.That(run.Board.Data[Read] & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        Assert.That(run.Sampled, Is.EqualTo(new[] { (ulong)(start + 27 * factor / 2) }), "sample-and-hold 13.5 ADC clocks after the start edge");
    }

    // ---- 24.9.1 ADLAR ----

    [TestCase(ADCH, 3400, 0x00, TestName = "Adlar_Immediately(ADCH by LDS before the write: right adjusted)")]
    [TestCase(ADCL, 3400, 0xCD, TestName = "Adlar_Immediately(ADCL by LDS before the write: right adjusted)")]
    [TestCase(ADCH, 3405, 0x33, TestName = "Adlar_Immediately(ADCH by LDS right after the write: left adjusted)")]
    [TestCase(ADCL, 3405, 0x40, TestName = "Adlar_Immediately(ADCL by LDS right after the write: left adjusted)")]
    [TestCase(ADCSRA, 3405, 0xC7, TestName = "Adlar_Immediately(ADCSRA right after the write: the next conversion in progress)")]
    [Description("ATmega328P 24.9.1 ADLAR: \"Changing the ADLAR bit will affect the ADC Data Register immediately, regardless of any ongoing conversions\"")]
    public void Adlar_Immediately(int register, int read, int expected)
    {
        // The first conversion, from ADEN | ADSC landing at 11, ends at 11 + 64 + 25 * 128 = 3275 with 205 = 0x0CD; ADSC again
        // lands at 3301 and the next conversion starts at the edge of 3403. ADLAR by STS in 3403 lands at 3404, and the
        // first read after it is the LDS whose access is in 3405
        var run = Execute("m328", f =>
        {
            var mux = f.Reg(REFS0);
            var left = f.Reg(REFS0 | ADLAR);
            var a = f.Reg(ADEN | ADSC | 7);
            var again = f.Reg(ADEN | ADSC | ADIF | 7);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, a).Sts(3300, ADCSRA, again);
            if (read < 3403) f.Lds(read, register).Sts(3403, ADMUX, left);
            else f.Sts(3403, ADMUX, left).Lds(read, register);
        }, read + 4);
        Assert.That(run.Board.Data[Read], Is.EqualTo(expected));
    }

    // ---- 24.5 / 24.5.1 channel selection around the start ----

    [TestCase(73, 614, TestName = "Selection_Until_The_Start(ADMUX landing at 74, before the start edge of 75: taken)")]
    [TestCase(74, 205, TestName = "Selection_Until_The_Start(ADMUX landing at 75, on the start edge: the next conversion, the emulator's tie)")]
    [TestCase(75, 205, TestName = "Selection_Until_The_Start(ADMUX landing at 76, after the start edge: locked)")]
    [Description("ATmega328P 24.5: \"The MUXn and REFS1:0 bits in the ADMUX Register are single buffered through a temporary register ... The channel and reference selection is continuously updated until a conversion is started. Once the conversion starts, the channel and reference selection is locked\"")]
    public void Selection_Until_The_Start(int write, int result)
    {
        // ADEN | ADSC by STS in 10 lands at 11: the first edge, the start, at 75, the completion at 75 + 25 * 128 = 3275
        var run = Execute("m328", f =>
        {
            var mux = f.Reg(REFS0);
            var other = f.Reg(REFS0 | 1);
            var a = f.Reg(ADEN | ADSC | 7);
            f.Sts(5, ADMUX, mux).Sts(10, ADCSRA, a).Sts(write, ADMUX, other);
        }, 3280);
        Assert.That((run.Board.Cpu.Mmio.Data[ADCSRA] & ADIF, Result(run.Board)), Is.EqualTo((ADIF, result)));
    }

    [TestCase(95, TestName = "Change_One_Adc_Clock_After_Adsc(ADSC landing on an edge)")]
    [TestCase(96, TestName = "Change_One_Adc_Clock_After_Adsc(ADSC landing one cycle after an edge)")]
    [TestCase(102, TestName = "Change_One_Adc_Clock_After_Adsc(ADSC landing one cycle before an edge)")]
    [Description("ATmega328P 24.5.1: \"In Single Conversion mode, always select the channel before starting the conversion. The channel selection may be changed one ADC clock cycle after writing one to ADSC\"; 24.5 \"The user is thus advised not to write new channel or reference selection values to ADMUX until one ADC clock cycle after ADSC is written\"; \"the new settings will affect the next ADC conversion\"")]
    public void Change_One_Adc_Clock_After_Adsc(int adscLanding)
    {
        // clk/8: ADEN by STS in 10 lands at 11, the ADC clock rises at 15 + 8k. ADSC lands at adscLanding, ADMUX (ADC1) one ADC
        // clock later. The conversion starts at 103 and, the first after ADEN, ends at 103 + 25 * 8 = 303; ADSC again lands at
        // 321, starts at 327 and samples at 339
        var run = Execute("m328", f =>
        {
            var mux = f.Reg(REFS0);
            var other = f.Reg(REFS0 | 1);
            var on = f.Reg(ADEN | 3);
            var a = f.Reg(ADEN | ADSC | 3);
            var again = f.Reg(ADEN | ADSC | ADIF | 3);
            f.Sts(6, ADMUX, mux).Sts(10, ADCSRA, on).Sts(adscLanding - 1, ADCSRA, a).Sts(adscLanding + 8 - 1, ADMUX, other)
                .Sts(320, ADCSRA, again);
        }, 440);
        Assert.Multiple(() =>
        {
            Assert.That(run.Channels, Is.EqualTo(new[] { 0, 1 }), "the conversion started keeps ADC0, the next takes ADC1");
            Assert.That(run.Sampled, Is.EqualTo(new ulong[] { 103 + 27 * 8 / 2, 339 }));
        });
    }

    // ---- 26.8.3 ADPS on the ATmega2560: the system clock, after CLKPR ----

    [TestCase(-1, TestName = "Adps_Divides_The_System_Clock(read at the cycle before)")]
    [TestCase(0, TestName = "Adps_Divides_The_System_Clock(read at the cycle of)")]
    [TestCase(1, TestName = "Adps_Divides_The_System_Clock(read at the cycle after)")]
    [Description("ATmega2560 26.8.3 ADPS: \"These bits determine the division factor between the XTAL frequency and the input clock to the ADC\"; 10.12: the System Clock Prescaler \"will affect the clock frequency of the CPU and all synchronous peripherals. clkI/O, clkADC, clkCPU, and clkFLASH are divided by a factor\"; 26.4 \"a prescaler, which generates an acceptable ADC clock frequency from any CPU frequency above 100 kHz\": with CLKPR dividing by 2 a first conversion at clk/128 still takes 25.5 x 128 CPU cycles")]
    public void Adps_Divides_The_System_Clock(int offset)
    {
        // CLKPR by STS in 5 and 7 (CLKPCE, then CLKPS = 0001 within four cycles); ADEN | ADSC by STS in 12 lands at 13
        const int landing = 13;
        const int complete = landing + 64 + 25 * 128;
        var run = Execute("m2560", f =>
        {
            var enable = f.Reg(0x80);
            var half = f.Reg(0x01);
            var mux = f.Reg(REFS0);
            var a = f.Reg(ADEN | ADSC | 7);
            f.Sts(5, CLKPR, enable).Sts(7, CLKPR, half).Sts(9, ADMUX, mux).Sts(landing - 1, ADCSRA, a).Lds(complete + offset, ADCSRA);
        }, complete + offset + 4);
        Assert.Multiple(() =>
        {
            Assert.That(run.Board.Clock!.Frequency, Is.EqualTo(8_000_000u), "CLKPR divides the 16 MHz system clock by 2");
            Assert.That(run.Board.Data[Read] & (ADIF | ADSC), Is.EqualTo(offset < 0 ? ADSC : ADIF));
        });
    }
}
