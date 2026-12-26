using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega328P 8.6.3 EECR, by firmware in the boot section of the Uno preset (BOOTSZ 11: 0x3F00), around the two rules the
/// second audit found broken: EERIE "The interrupt will not be generated during EEPROM write or SPM", and EEPE "The EEPROM
/// can not be programmed during a CPU write to the Flash memory". The edges: an EERIE set before the SPM, a sleep through
/// the page operation, a reset in the middle of it, and the lock bit write.
/// </summary>
[TestFixture]
public class Mega328EepromDuringSelfProgrammingTests
{
    // An RWW page erase from the boot section, during which the CPU runs on
    private const string StartRwwErase = @"
            ldi r30, 0x00
            ldi r31, 0x01
            ldi r16, 0x03       ; PGERS | SPMEN
            out 0x37, r16
            spm";

    private static ArduinoUnoSimulation Boot(string body)
    {
        var uno = new ArduinoUnoSimulation();
        uno.WithAsm($@"
            jmp 0x7E00
.org 0x7E00
            rjmp boot
.org 0x7E58
            reti                ; EE READY, with the vectors in the boot section
.org 0x7E80
boot:
            ldi r16, 0x01
            ldi r17, 0x02
            out 0x35, r16       ; IVCE
            out 0x35, r17       ; IVSEL: the RWW section stays blocked after a page operation until RWWSRE
{body}");
        return uno;
    }

    [Test(Description = "8.6.3 EERIE: \"The interrupt will not be generated during EEPROM write or SPM\". EERIE set and I set before the " +
                        "SPM; the request is there and is taken back by the erase; the CPU sleeps in idle through the erase and EE READY " +
                        "wakes it only once the erase is over")]
    public void EeReady_SetBeforeTheSpm_WaitsForTheEnd_AlsoAsleep()
    {
        var uno = Boot(@"
            ldi r16, 0x08
            out 0x1F, r16       ; EERIE
" + StartRwwErase + @"
            ldi r16, 0x01
            out 0x33, r16       ; idle
            sei
            sleep
            in r20, 0x37
            break");
        bool? busyAtDispatch = null;
        var sleptDuringErase = false;
        uno.Cpu.OnSleep += _ => sleptDuringErase = uno.SelfProgramming.Busy;
        uno.Cpu.OnInterruptDispatch += (_, _) => busyAtDispatch ??= uno.SelfProgramming.Busy;
        uno.RunToBreak(1_000_000);
        Assert.Multiple(() =>
        {
            Assert.That(sleptDuringErase, Is.True, "asleep while the erase runs");
            Assert.That(busyAtDispatch, Is.False, "served after the erase");
            Assert.That(uno.Data[20] & 0x01, Is.Zero, "SPMEN clear after the wake-up");
        });
    }

    [Test(Description = "8.6.3 EEPE: \"The EEPROM can not be programmed during a CPU write to the Flash memory\" and 27.8.11 \"If a reset " +
                        "occurs while a write operation is in progress, the write operation will be completed\": after a reset in the " +
                        "middle of an RWW page erase, the flash write is over and the EEPROM sequence programs the byte")]
    public void AfterAResetDuringTheErase_TheEepromIsProgrammed()
    {
        var uno = Boot(StartRwwErase + @"
            break");
        uno.RunToBreak();
        Assert.That(uno.SelfProgramming.Busy, Is.True, "the erase runs");
        uno.Reset();
        var busyAfterReset = uno.SelfProgramming.Busy;
        var program = new AVR8Sharp.Core.Utils.AvrAssembler().Assemble(@"
            ldi r16, 7
            out 0x21, r16
            ldi r16, 0x42
            out 0x20, r16
            sbi 0x1F, 2
            sbi 0x1F, 1
        loop:
            rjmp loop");
        for (var i = 0; i < program.Length / 2; i++)
            uno.Cpu.ProgramMemory[0x3F00 + i] = (ushort)(program[2 * i] | program[2 * i + 1] << 8);
        uno.Cpu.Pc = 0x3F00;
        uno.RunMilliseconds(5);
        Assert.Multiple(() =>
        {
            Assert.That(busyAfterReset, Is.False, "the reset completed the erase");
            Assert.That(uno.Eeprom.Backend.ReadMemory(7), Is.EqualTo(0x42));
        });
    }

    [Test(Description = "8.6.3 EEPE during the boot lock bit write of 27.8.7 (SPM with BLBSET, 3.7-4.5 ms, the CPU runs on): the emulator " +
                        "takes it as a CPU write to the flash as well, so the EEPROM sequence programs nothing and EEPE reads zero")]
    public void DuringALockBitWrite_TheEepromIsNotProgrammed()
    {
        var uno = Boot(@"
            ldi r16, 0xFF
            mov r0, r16         ; no lock bit programmed
            ldi r16, 0x09       ; BLBSET | SPMEN
            out 0x37, r16
            spm
            ldi r16, 7
            out 0x21, r16
            ldi r16, 0x42
            out 0x20, r16
            sbi 0x1F, 2
            sbi 0x1F, 1
            in r20, 0x1F
            in r21, 0x37
            break");
        uno.RunToBreak();
        uno.RunMilliseconds(10);
        Assert.Multiple(() =>
        {
            Assert.That(uno.Data[21] & 0x01, Is.EqualTo(0x01), "SPMEN: the lock bit write is in progress");
            Assert.That(uno.Data[20] & 0x02, Is.Zero, "EEPE");
            Assert.That(uno.Eeprom.Backend.ReadMemory(7), Is.EqualTo(0xFF), "nothing programmed");
        });
    }
}
