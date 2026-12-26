using AVR8Sharp.Core;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATtiny24/44/84 (Atmel-8006K) chapter 4 (AVR CPU Core), on the ATtiny84 preset: the ledger lines whose cited tests ran on a bare core
/// or on another chip (fourth audit).
/// </summary>
[TestFixture]
public class Audit4Attiny84CoreCpuTests
{
    static byte R(AvrTestSimulation sim, int reg) => sim.Cpu.Mmio.Data[reg];

    // INT0 on vector 1, held low by the host: a request pending from the moment GIMSK enables it
    const string Int0Vector = "rjmp main\nrjmp isr\n";

    [Test(Description = "4.1: \"Most AVR instructions have a single 16-bit word format but 32-bit wide instructions also exist\": LDS and STS take two " +
                        "words of flash, NOP one")]
    public void InstructionsAreOneOrTwoWords()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("lds r16, 0x60\nsts 0x61, r16\nnop\nbreak");
        var pcs = new List<uint>();
        for (var i = 0; i < 3; i++) { sim.RunInstructions(1); pcs.Add(sim.Cpu.Pc); }
        Assert.That(pcs, Is.EqualTo(new uint[] { 2, 4, 5 }));
    }

    [TestCase("24", 0x0DF)]
    [TestCase("44", 0x15F)]
    [TestCase("84", 0x25F)]
    [Description("4.5.1: SPH 0x3E (0x5E), SPL 0x3D (0x5D), initial value RAMEND; 5.2 Figure 5-2: RAMEND 0x0DF/0x015F/0x025F. Firmware reads the " +
                 "stack pointer with IN as its first instructions")]
    public void StackPointerStartsAtRamEnd(string chip, int ramEnd)
    {
        var sim = chip switch { "24" => ATtinyX4Simulation.ATtiny24(), "44" => ATtinyX4Simulation.ATtiny44(), _ => ATtinyX4Simulation.ATtiny84() };
        sim.WithAsm("in r16, 0x3D\nin r17, 0x3E\nbreak");
        sim.RunToBreak();
        Assert.That(R(sim, 16) | R(sim, 17) << 8, Is.EqualTo(ramEnd));
    }

    [Test(Description = "4.1: \"The Stack is effectively allocated in the general data SRAM ... The Stack Pointer (SP) is read/write accessible in the I/O " +
                        "space\"; 4.5: \"the Stack is implemented as growing from higher memory locations to lower memory locations ... The Stack Pointer " +
                        "is decremented by one when data is pushed onto the Stack with the PUSH instruction ... incremented by one when data is popped\"")]
    public void StackLivesInSramAndPushDecrementsByOne()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r16, 0x40
            out 0x3D, r16
            ldi r16, 0x01
            out 0x3E, r16       ; SP = 0x140
            in r18, 0x3D
            in r19, 0x3E
            ldi r20, 0xA5
            push r20
            in r21, 0x3D
            ldi r20, 0x3C
            push r20
            in r24, 0x3D
            pop r22
            pop r25
            in r23, 0x3D
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 18) | R(sim, 19) << 8, Is.EqualTo(0x140), "SP read back through IN");
            Assert.That(sim.Data[0x140], Is.EqualTo(0xA5), "first PUSH at SP, in the SRAM");
            Assert.That(sim.Data[0x13F], Is.EqualTo(0x3C), "second PUSH one lower");
            Assert.That(R(sim, 21), Is.EqualTo(0x3F), "PUSH: SP - 1");
            Assert.That(R(sim, 24), Is.EqualTo(0x3E));
            Assert.That(R(sim, 22), Is.EqualTo(0x3C), "POP takes the last pushed");
            Assert.That(R(sim, 25), Is.EqualTo(0xA5));
            Assert.That(R(sim, 23), Is.EqualTo(0x40), "POP: SP + 1 each");
        });
    }

    [TestCase("add", 0x7F, 0x01, 0x2C, TestName = "ADD 0x7F + 0x01: H V N, S = N ^ V = 0")]
    [TestCase("add", 0xFF, 0x01, 0x23, TestName = "ADD 0xFF + 0x01: H Z C")]
    [TestCase("sub", 0x01, 0x02, 0x35, TestName = "SUB 0x01 - 0x02: H S N C")]
    [TestCase("sub", 0x80, 0x01, 0x38, TestName = "SUB 0x80 - 0x01: H S V")]
    [TestCase("and", 0xF0, 0x0F, 0x02, TestName = "AND 0xF0 & 0x0F: Z")]
    [TestCase("eor", 0x80, 0x00, 0x14, TestName = "EOR 0x80 ^ 0x00: S N")]
    [Description("4.3: \"the Status Register is updated after all ALU operations, as specified in the Instruction Set Reference\"; 4.3.1: H half carry, " +
                 "\"S = N xor V\", V two's complement overflow, N negative, Z zero, C carry; SREG starts at 0")]
    public void SregFollowsTheAluResult(string op, int a, int b, int sreg)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm($"ldi r16, {a}\nldi r17, {b}\n{op} r16, r17\nin r18, 0x3F\nbreak");
        sim.RunToBreak();
        Assert.That(R(sim, 18), Is.EqualTo(sreg));
    }

    [Test(Description = "4.3.1 Bit 6 T: \"A bit from a register in the Register File can be copied into T by the BST instruction, and a bit in T can be " +
                        "copied into a bit in a register in the Register File by the BLD instruction\"")]
    public void BstAndBldUseT()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("ldi r16, 0x08\nbst r16, 3\nin r18, 0x3F\nldi r17, 0\nbld r17, 5\nbst r17, 0\nin r19, 0x3F\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 18), Is.EqualTo(0x40), "T set from bit 3");
            Assert.That(R(sim, 17), Is.EqualTo(0x20), "bit 5 loaded from T");
            Assert.That(R(sim, 19), Is.Zero, "T cleared from bit 0");
        });
    }

    [Test(Description = "4.3.1 Bit 7 I: \"The I-bit can also be set and cleared by the application with the SEI and CLI instructions\"")]
    public void SeiAndCliSetAndClearI()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm("sei\nin r16, 0x3F\ncli\nin r17, 0x3F\nbreak");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 16), Is.EqualTo(0x80));
            Assert.That(R(sim, 17), Is.Zero);
        });
    }

    [Test(Description = "4.3: \"The Status Register is neither automatically stored when entering an interrupt routine, nor restored when returning " +
                        "from an interrupt\"; 4.7 \"Note that the Status Register is not automatically stored when entering an interrupt routine, nor " +
                        "restored when returning from an interrupt routine\": the handler sees T of the main line (and I cleared), and Z and C it sets " +
                        "are still set after RETI")]
    public void SregIsNotSavedAcrossAnInterrupt()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Int0Vector + @"
        isr:
            in r21, 0x3F
            sez
            sec
            out 0x3B, r1        ; INT0 masked again
            reti
        main:
            set
            ldi r16, 0x40
            out 0x3B, r16       ; INT0, low level
            sei
            nop
            in r20, 0x3F
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 21), Is.EqualTo(0x40), "in the handler: T from the main line, I cleared");
            Assert.That(R(sim, 20), Is.EqualTo(0x80 | 0x40 | 0x02 | 0x01), "after RETI: I, T, and the handler's Z and C");
        });
    }

    [Test(Description = "4.4.1: X, Y and Z \"have functions as fixed displacement, automatic increment, and automatic decrement\"; 5.2: \"Direct, " +
                        "Indirect with Displacement, Indirect, Indirect with Pre-decrement, and Indirect with Post-increment ... The Indirect with " +
                        "Displacement mode reaches 63 address locations from the base address given by the Y- or Z-register\"; 5.4: \"All I/O locations " +
                        "may be accessed by the LD/LDS/LDD and ST/STS/STD instructions\" at the I/O address + 0x20")]
    public void AddressingModesReachSramAndIo()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r26, 0x60
            ldi r27, 0x00
            ldi r16, 0x11
            st X+, r16          ; 0x60, X = 0x61
            ldi r16, 0x22
            st X, r16           ; 0x61
            ldi r28, 0x00
            ldi r29, 0x01
            ldi r16, 0x33
            st -Y, r16          ; Y = 0xFF
            ldi r30, 0x00
            ldi r31, 0x01
            ldi r16, 0x44
            std Z+63, r16       ; 0x13F
            ldd r17, Z+63
            ld r18, -X          ; X = 0x60
            ld r19, Y+          ; Y = 0x100
            mov r2, r26
            mov r3, r28
            mov r4, r29
            ldi r28, 0x00
            ldi r29, 0x00
            ldi r16, 0x5A
            std Y+51, r16        ; GPIOR0 (I/O 0x13, data 0x33) by STD
            in r20, 0x13
            ldi r16, 0x6B
            out 0x14, r16       ; GPIOR1
            ldd r21, Y+52        ; by LDD
            ldi r30, 0x35
            ldi r31, 0
            ldi r16, 0x7C
            st Z, r16           ; GPIOR2 by ST
            ld r22, Z           ; and LD
            ldi r16, 0x3C
            std Z+63, r16
            ldd r23, Z+63       ; 0x35 + 63 = 0x74, the SRAM
            break");
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Data[0x60], Is.EqualTo(0x11), "ST X+");
            Assert.That(sim.Data[0x61], Is.EqualTo(0x22), "ST X after the increment");
            Assert.That(sim.Data[0xFF], Is.EqualTo(0x33), "ST -Y");
            Assert.That(sim.Data[0x13F], Is.EqualTo(0x44), "STD Z+63");
            Assert.That(R(sim, 17), Is.EqualTo(0x44), "LDD Z+63");
            Assert.That(R(sim, 18), Is.EqualTo(0x11), "LD -X");
            Assert.That(R(sim, 19), Is.EqualTo(0x33), "LD Y+");
            Assert.That(R(sim, 2), Is.EqualTo(0x60), "X after the pre-decrement");
            Assert.That(R(sim, 3) | R(sim, 4) << 8, Is.EqualTo(0x100), "Y after the post-increment");
            Assert.That(R(sim, 20), Is.EqualTo(0x5A), "STD into the I/O space");
            Assert.That(R(sim, 21), Is.EqualTo(0x6B), "LDD from the I/O space");
            Assert.That(R(sim, 22), Is.EqualTo(0x7C), "ST and LD on the I/O space");
            Assert.That(sim.Data[0x74], Is.EqualTo(0x3C), "displacement 63 from an I/O address");
            Assert.That(R(sim, 23), Is.EqualTo(0x3C));
        });
    }

    [Test(Description = "5.2.1: \"The internal data SRAM access is performed in two clkCPU cycles\"; Table 23: every LD, LDD, ST and STD form 2 cycles")]
    public void SramAccessTakesTwoCycles()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            ldi r26, 0x80
            ldi r27, 0
            ldi r28, 0x90
            ldi r29, 0
            ldi r30, 0xA0
            ldi r31, 0
            ld r16, X
            ld r16, X+
            ld r16, -X
            ld r16, Y+
            ld r16, -Y
            ldd r16, Y+5
            ld r16, Z+
            ld r16, -Z
            ldd r16, Z+5
            st X, r16
            st X+, r16
            st -X, r16
            st Y+, r16
            st -Y, r16
            std Y+5, r16
            st Z+, r16
            st -Z, r16
            std Z+5, r16
            break");
        sim.RunInstructions(6);
        var steps = new List<ulong>();
        for (var i = 0; i < 18; i++)
        {
            var c = sim.Cpu.Cycles;
            sim.RunInstructions(1);
            steps.Add(sim.Cpu.Cycles - c);
        }
        Assert.That(steps, Has.All.EqualTo(2UL));
    }

    [Test(Description = "4.7: \"hardware clears the corresponding Interrupt Flag. Interrupt Flags can also be cleared by writing a logic one to the flag " +
                        "bit position(s) to be cleared\": a zero written to INTF0 leaves it, a one clears it")]
    public void WritingOneClearsAFlag()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(@"
            nop
            nop
            nop
            nop
            in r16, 0x3A
            ldi r17, 0xBF       ; every bit but INTF0
            out 0x3A, r17
            in r18, 0x3A
            ldi r17, 0x40
            out 0x3A, r17
            in r19, 0x3A
            break");
        sim.Cpu.WriteData(0x55, 0x03);      // INT0 rising edge, GIMSK 0: no interrupt
        sim.PortB.SetPinValue(2, true);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(R(sim, 16) & 0x40, Is.EqualTo(0x40), "INTF0 set by the edge");
            Assert.That(R(sim, 18) & 0x40, Is.EqualTo(0x40), "a zero leaves it");
            Assert.That(R(sim, 19) & 0x40, Is.Zero, "a one clears it");
        });
    }

    [Test(Description = "4.7: \"When the AVR exits from an interrupt, it will always return to the main program and execute one more instruction before " +
                        "any pending interrupt is served\": with INT0 held low the handler is entered after each single main-line instruction")]
    public void OneMainInstructionAfterEachReti()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Int0Vector + "isr: reti\nmain: ldi r16, 0x40\nout 0x3B, r16\nsei\n" +
                    string.Concat(Enumerable.Repeat("inc r20\n", 20)) + "cli\nbreak");
        var seen = new List<int>();
        sim.Cpu.OnInterruptDispatch += (_, _) => seen.Add(R(sim, 20));
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.That(seen, Is.EqualTo(Enumerable.Range(1, 20)), "r20 at each entry: one INC between two entries");
    }

    [Test(Description = "4.7: \"When using the SEI instruction to enable interrupts, the instruction following SEI will be executed before any pending " +
                        "interrupts\", the example \"sei; sleep ; note: will enter sleep before any pending interrupt(s)\"")]
    public void SleepAfterSeiRunsBeforeThePendingInterrupt()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Int0Vector + @"
        isr:
            ldi r21, 1
            out 0x3B, r1
            reti
        main:
            ldi r16, 0x40
            out 0x3B, r16       ; INT0 low level: pending, I clear
            ldi r16, 0x20
            out 0x35, r16       ; SE, idle
            sei
            sleep
            ldi r22, 1
            break");
        var handlerAtSleep = new List<int>();
        sim.Cpu.OnSleep += _ => handlerAtSleep.Add(R(sim, 21));
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(handlerAtSleep, Is.EqualTo(new[] { 0 }), "SLEEP ran once, before the handler");
            Assert.That(R(sim, 21), Is.EqualTo(1), "the handler ran after it");
            Assert.That(R(sim, 22), Is.EqualTo(1), "then the main line");
        });
    }

    [Test(Description = "4.7.1: \"The interrupt execution response for all the enabled AVR interrupts is four clock cycles minimum. After four clock " +
                        "cycles the Program Vector address for the actual interrupt handling routine is executed. During this four clock cycle period, " +
                        "the Program Counter is pushed onto the Stack\"; 4.1 \"During interrupts and subroutine calls, the return address Program Counter " +
                        "(PC) is stored on the Stack\": SEI 1 + NOP 1 + 4 + RJMP 2 + POP 2 + POP 2, and the return address is the instruction after the NOP")]
    public void InterruptResponseIsFourCyclesAndPushesThePc()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Int0Vector + @"
        isr:
            pop r24             ; word 2
            pop r25
            break
        main:
            ldi r16, 0x40       ; word 5
            out 0x3B, r16
            sei                 ; word 7
            nop
            nop                 ; word 9: the return address
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunInstructions(3);
        var start = sim.Cpu.Cycles;
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Pc, Is.EqualTo(4u), "in the handler");
            Assert.That(sim.Cpu.Cycles - start, Is.EqualTo(1UL + 1 + 4 + 2 + 2 + 2));
            Assert.That(R(sim, 24) << 8 | R(sim, 25), Is.EqualTo(9), "the PC pushed");
        });
    }

    [Test(Description = "4.7.1: \"A return from an interrupt handling routine takes four clock cycles. During these four clock cycles, the Program " +
                        "Counter (two bytes) is popped back from the Stack, the Stack Pointer is incremented by two, and the I-bit in SREG is set\"")]
    public void RetiTakesFourCyclesPopsTwoBytesAndSetsI()
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.WithAsm(Int0Vector + @"
        isr:
            in r20, 0x3D        ; word 2
            out 0x3B, r1
            reti                ; word 4
        main:
            ldi r16, 0x40
            out 0x3B, r16
            sei
            nop
            nop                 ; word 9
            break");
        sim.PortB.SetPinValue(2, false);
        sim.RunUntil(s => s.Cpu.Pc == 4);
        var c = sim.Cpu.Cycles;
        sim.RunInstructions(1);
        Assert.Multiple(() =>
        {
            Assert.That(sim.Cpu.Cycles - c, Is.EqualTo(4UL), "RETI");
            Assert.That(R(sim, 20), Is.EqualTo((0x25F - 2) & 0xFF), "SP in the handler");
            Assert.That(sim.Cpu.Sp, Is.EqualTo(0x25F), "SP + 2");
            Assert.That(sim.Cpu.Pc, Is.EqualTo(9u), "the PC popped");
            Assert.That(sim.Cpu.ReadData(0x5F) & 0x80, Is.EqualTo(0x80), "I set");
        });
    }

    [TestCase((byte)0x20, (byte)0xE2, 0, TestName = "Idle: four cycles of halt")]
    [TestCase((byte)0x30, (byte)0xE2, 6, TestName = "Power-down on the calibrated RC oscillator: 6 CK and four")]
    [TestCase((byte)0x30, (byte)0xF9, 16384, TestName = "Power-down on a crystal, CKSEL0 = 1 and SUT = 11: 16K CK and four")]
    [Description("4.7.1: \"If an interrupt occurs when the MCU is in sleep mode, the interrupt execution response time is increased by four clock " +
                 "cycles. This increase comes in addition to the start-up time from the selected sleep mode\"; 7.1: \"The MCU is then halted for four " +
                 "cycles in addition to the start-up time, executes the interrupt routine, and resumes execution from the instruction following " +
                 "SLEEP\"; 6.2: from power-down the start-up time of the clock source (Tables 6-5 and 6-10). An INT0 low level wakes the MCU")]
    public void WakeUpAddsFourCyclesToTheStartUpTime(byte mcucr, byte lowFuse, int startUp)
    {
        var sim = ATtinyX4Simulation.ATtiny84();
        sim.SelfProgramming.LowFuse = lowFuse;
        sim.WithAsm(Int0Vector + $@"
        isr:
            ldi r21, 1
            out 0x3B, r1
            reti
        main:
            ldi r16, 0x40
            out 0x3B, r16
            ldi r16, 0x{mcucr:X2}
            out 0x35, r16
            sei
            sleep
            ldi r22, 1
            break");
        sim.PortB.SetPinValue(2, true);
        sim.RunCycles(100);
        Assert.That(sim.Cpu.IsSleeping, Is.True);
        var dispatched = 0UL;
        var mainAtDispatch = -1;
        sim.Cpu.OnInterruptDispatch += (_, _) => { dispatched = sim.Cpu.Cycles; mainAtDispatch = R(sim, 22); };
        var request = sim.Cpu.Cycles;
        sim.PortB.SetPinValue(2, false);
        sim.RunToBreak();
        Assert.Multiple(() =>
        {
            Assert.That(dispatched - request, Is.InRange((ulong)startUp + 4, (ulong)startUp + 4 + 2), "start-up time and four");
            Assert.That(mainAtDispatch, Is.Zero, "the handler before the instruction after SLEEP");
            Assert.That(R(sim, 21), Is.EqualTo(1));
            Assert.That(R(sim, 22), Is.EqualTo(1), "then the instruction after SLEEP");
        });
    }
}
