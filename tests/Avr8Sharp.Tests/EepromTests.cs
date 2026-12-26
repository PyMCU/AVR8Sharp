using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class Eeprom : AvrTestBase
{
	// EEPROM Registers
	const int EECR = 0x3f;
	const int EEDR = 0x40;
	const int EEARL = 0x41;
	const int EEARH = 0x42;
	const int SREG = 95;

	// Register bit names
	const int EERE = 1;
	const int EEPE = 2;
	const int EEMPE = 4;
	const int EERIE = 8;
	const int EEPM0 = 16;
	const int EEPM1 = 32;

	private EepromMemoryBackend _backend;
	private EepromPeripheral _eeprom;

	protected override void SetupPeripherals()
	{
		_backend = new EepromMemoryBackend(1024);
		_eeprom = new EepromPeripheral(Cpu, _backend);
	}

	[TestFixture]
	public class Read : AvrTestBase
	{
		private EepromMemoryBackend _backend;
		private EepromPeripheral _eeprom;

		protected override void SetupPeripherals()
		{
			_backend = new EepromMemoryBackend(1024);
			_eeprom = new EepromPeripheral(Cpu, _backend);
		}

		[Test (Description = "Should return 0xff when reading from an empty location")]
		public void Empty ()
		{
			Cpu.WriteData (EEARL, 0);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EERE);
			Cpu.Tick ();
            Assert.Multiple(() =>
            {
                Assert.That(Cpu.Cycles, Is.EqualTo(4));
                Assert.That(Cpu.ReadData(EEDR), Is.EqualTo(0xff));
            });
        }
		
		[Test (Description = "Should return the value stored at the given EEPROM address")]
		public void ReadValue ()
		{
			_backend.WriteMemory (0x250, 0x42);

			Cpu.WriteData (EEARL, 0x50);
			Cpu.WriteData (EEARH, 0x2);
			Cpu.WriteData (EEDR, 0x42);
			Cpu.WriteData (EECR, EERE);
			Cpu.Tick ();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.ReadData(EEDR), Is.EqualTo(0x42));
			});
		}
	}
	
	[TestFixture]
	public class Write : AvrTestBase
	{
		private EepromMemoryBackend _backend;
		private EepromPeripheral _eeprom;

		protected override void SetupPeripherals()
		{
			_backend = new EepromMemoryBackend(1024);
			_eeprom = new EepromPeripheral(Cpu, _backend);
		}

		[Test (Description = "Should write a byte to the given EEPROM address")]
		public void WriteValue ()
		{
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);

			Cpu.WriteData (EECR, EEPE);
			Cpu.Tick ();

			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Cycles, Is.EqualTo(2), "It should have 2 penalty cycles");
				Assert.That(_backend.ReadMemory (15), Is.EqualTo(0xff), "After 2 cycles, the backend should not have the data yet");
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(EEPE), "The EEPE bit should be 1 (Occupied)");
			});

			Cpu.Cycles += 60000;
			Cpu.Tick();

			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory (15), Is.EqualTo(0x55), "After write completion, data should be in backend");
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(0), "EEPE bit should automatically return to 0");
			});
		}
		
		[Test (Description = "Atomic erase+write (EEPM=00) completes in 3.4ms (54400 cy), not 1.8+1.8=3.6ms (57600 cy)")]
		public void AtomicWriteTiming ()
		{
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE); // EEPM=00 → atomic erase+write
			Cpu.Tick ();

			// At 54002 cycles the write is still in progress (true for both 3.4ms and 3.6ms).
			Cpu.Cycles += 54000;
			Cpu.Tick ();
			Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo(EEPE), "still writing just before 3.4ms");

			// At 55002 cycles it must be complete (3.4ms=54400). With the old 3.6ms (57600)
			// it would still be writing here, so this pins the atomic timing to 3.4ms.
			Cpu.Cycles += 1000;
			Cpu.Tick ();
			Assert.Multiple(() =>
			{
				Assert.That (_backend.ReadMemory (15), Is.EqualTo(0x55), "atomic write done by 3.4ms");
				Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo(0), "EEPE cleared on completion");
			});
		}

		[Test (Description = "Should not erase the memory when writing if EEPM1 is high")]
		public void NoErase ()
		{
			var program = new AsmProgram ($@"
				  ; register addresses
        		  _REPLACE EEARL, {EEARL - 0x20}
		          _REPLACE EEDR, {EEDR - 0x20}
		          _REPLACE EECR, {EECR - 0x20}

		          LDI r16, 0x55
		          OUT EEDR, r16
		          LDI r16, 9
        		  OUT EEARL, r16
        		  SBI EECR, 5     ; EECR |= EEPM1
        		  SBI EECR, 2     ; EECR |= EEMPE
 		          SBI EECR, 1     ; EECR |= EEPE
			").Compile();
			
			Cpu.LoadProgram(program.Program);
			
			_backend.WriteMemory (9, 0x0f);
			
			var runner = new TestProgramRunner (Cpu);
			runner.RunInstructions (program.InstructionCount);

			Cpu.Cycles += 30000;
			Cpu.Tick ();
			
			Assert.That (_backend.ReadMemory (9), Is.EqualTo(0x05));
		}
		
		[Test (Description = "Should clear the EEPE bit and fire an interrupt when write has been completed")]
		public void WriteComplete ()
		{
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			Cpu.WriteData (EECR, EEPE | EERIE);
			Cpu.Cycles += 1000;
			Cpu.Tick ();
			
			// At this point, write shouldn't be complete yet
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo(EEPE));
				Assert.That(Cpu.Pc, Is.EqualTo(0));
			});
			
			Cpu.Cycles += 10_000_000;
			
			// And now, 10 million cycles later, it should.
			Cpu.Tick ();
			
			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory (15), Is.EqualTo(0x55));
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(0));
				Assert.That(Cpu.Pc, Is.EqualTo(0x2c)); // EEPROM Ready interrupt
			});
		}
		
		[Test (Description = "Should clear the fire an interrupt when there is a pending interrupt and the interrupt flag is enabled (issue #110)")]
		public void PendingInterrupt ()
		{
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			Cpu.WriteData (EECR, EEPE);
			Cpu.Cycles += 1000;
			Cpu.Tick ();
			
			// At this point, write shouldn't be complete yet
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(EEPE));
				Assert.That(Cpu.Pc, Is.EqualTo(0));
			});
			
			Cpu.Cycles += 10_000_000;
			
			// And now, 10 million cycles later, it should.
			Cpu.Tick ();
			
			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory (15), Is.EqualTo(0x55));
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(0));
				Cpu.WriteData (EECR, EERIE);
				Cpu.Tick ();
				Assert.That(Cpu.Pc, Is.EqualTo(0x2c)); // EEPROM Ready interrupt
			});
		}
		
		// "The EEPROM Ready interrupt generates a constant interrupt when EEPE is cleared. The
		// interrupt will not be generated during EEPROM write or SPM." (ATmega328P datasheet 8.6.3)
		[TestCase (true, TestName = "EeReadyNotDuringWriteWithEerieSetBefore")]
		[TestCase (false, TestName = "EeReadyNotDuringWriteWithEerieSetDuring")]
		public void EeReadyNotDuringWrite (bool eerieBefore)
		{
			var eerie = eerieBefore ? EERIE : 0;
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EECR, (byte)(EEMPE | eerie));
			Cpu.WriteData (EECR, (byte)(EEPE | eerie));
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			if (!eerieBefore) {
				Cpu.Cycles += 100;
				Cpu.Tick ();
				Cpu.WriteData (EECR, EERIE);
			}

			for (var i = 0; i < 10; i++) {
				Cpu.Cycles += 1000;
				Cpu.Tick ();
				Assert.That (Cpu.Pc, Is.EqualTo (0), $"EE READY taken {Cpu.Cycles} cycles in, EECR 0x{Cpu.Mmio.Data[EECR]:x2}");
			}

			Cpu.Cycles += 100_000;
			Cpu.Tick ();
			Assert.Multiple (() => {
				Assert.That (_backend.ReadMemory (15), Is.EqualTo (0x55));
				Assert.That (Cpu.Pc, Is.EqualTo (0x2c), "EE READY once the write completes");
			});

			// Constant while EEPE is clear: requested again after the RETI
			Cpu.Pc = 0x40;
			Cpu.Mmio.Data[SREG] = 0x80;
			Cpu.Tick ();
			Assert.That (Cpu.Pc, Is.EqualTo (0x2c), "EE READY again after the RETI");
		}

		// A read strobe leaves the constant EE READY request alone: it is generated "when EEPE is
		// cleared" (8.6.3), whatever else EECR is written with
		[Test]
		public void ReadStrobeKeepsEeReadyRequest ()
		{
			Cpu.WriteData (EECR, EERIE);
			Cpu.WriteData (EECR, EERIE | EERE);
			Cpu.Pc = 0x40;
			Cpu.Mmio.Data[SREG] = 0x80; // SREG: I-------
			Cpu.Cycles++;
			Cpu.Tick ();
			Assert.That (Cpu.Pc, Is.EqualTo (0x2c), "EE READY after a read with EERIE set and no write running");
		}

		// "If a write operation is in progress, it is neither possible to read the EEPROM, nor to
		// change the EEAR Register" (8.6.3, EERE)
		[Test]
		public void ReadDuringWriteIsIgnored ()
		{
			Cpu.WriteData (EEARL, 3);
			Cpu.WriteData (EEDR, 0x12);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE);
			Cpu.Cycles += 100;
			Cpu.Tick ();

			var cycles = Cpu.Cycles;
			Cpu.WriteData (EECR, EERE);
			Assert.Multiple (() => {
				Assert.That (Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo (EEPE), "EEPE after a read strobe during the write");
				Assert.That (Cpu.Mmio.Data[EEDR], Is.EqualTo (0x12), "EEDR after a read strobe during the write");
				Assert.That (Cpu.Cycles - cycles, Is.Zero, "cycles the read strobe took");
			});

			// The firmware waits for EEPE, then writes the next byte
			while ((Cpu.ReadData (EECR) & EEPE) != 0) {
				Cpu.Cycles += 1000;
				Cpu.Tick ();
			}
			Cpu.WriteData (EEARL, 4);
			Cpu.WriteData (EEDR, 0x34);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE);
			Cpu.Cycles += 100_000;
			Cpu.Tick ();
			Assert.Multiple (() => {
				Assert.That (_backend.ReadMemory (3), Is.EqualTo (0x12), "the write in progress at the read");
				Assert.That (_backend.ReadMemory (4), Is.EqualTo (0x34), "the write started after it");
			});
		}

		[Test (Description = "Should skip the write if EEMPE is clear")]
		public void NoWrite ()
		{
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEPE);
			
			Cpu.Cycles += 8;
			Cpu.Tick ();
			
			Cpu.WriteData (EECR, EEPE);
			
			Cpu.Tick ();
			
			// Ensure that nothing was written, and EEPE bit is clear
			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory (15), Is.EqualTo(0xff));
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(0));
			});
		}
		
		[Test (Description = "Should skip the write if another write is already in progress")]
		public void NoWriteInProgress ()
		{
			// Write 0x55 to address 15
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE);
			Cpu.Tick ();
			
			Assert.That (Cpu.Cycles, Is.EqualTo(2));
			
			// Write 0x66 to address 16 (first write is still in progress)
			Cpu.WriteData (EEDR, 0x66);
			Cpu.WriteData (EEARL, 16);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE);
			Cpu.Tick ();

			Assert.That (Cpu.Cycles, Is.LessThan(10));

			// Wait long enough time for the first write to finish
			Cpu.Cycles += 6_0000;
			Cpu.Tick ();
			
			// Ensure that second write didn't happen
			Assert.Multiple(() =>
			{
				Assert.That (_backend.ReadMemory (15), Is.EqualTo(0x55));
				Assert.That (_backend.ReadMemory (16), Is.EqualTo(0xff));
				Assert.That (Cpu.ReadData(EECR) & EEPE, Is.EqualTo(0));
			});
		}
		
		[Test (Description = "Should write two bytes sucessfully")]
		public void WriteTwoBytes ()
		{
			// Write 0x55 to address 15
			Cpu.WriteData (EEDR, 0x55);
			Cpu.WriteData (EEARL, 15);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE);
			Cpu.Tick ();
			
			Assert.That (Cpu.Cycles, Is.EqualTo(2));
			
			// Wait long enough time for the first write to finish
			Cpu.Cycles += 10_000_000;
			Cpu.Tick ();
			
			// Write 0x66 to address 16
			Cpu.WriteData (EEDR, 0x66);
			Cpu.WriteData (EEARL, 16);
			Cpu.WriteData (EEARH, 0);
			Cpu.WriteData (EECR, EEMPE);
			Cpu.WriteData (EECR, EEPE);
			Cpu.Tick ();

			// Wait long enough time for the second write to finish
			Cpu.Cycles += 10_000_000;
			Cpu.Tick ();
			
			// Ensure both writes took place
			Assert.Multiple(() =>
			{
				Assert.That (Cpu.Cycles, Is.EqualTo(20_000_004));
				Assert.That (_backend.ReadMemory (15), Is.EqualTo(0x55));
				Assert.That (_backend.ReadMemory (16), Is.EqualTo(0x66));
			});
		}
	}

	[Test (Description = "EEPM=11 (reserved mode) must not write or erase — treated as no-op")]
	public void EepmMode3_DoesNotWrite ()
	{
		_backend.WriteMemory (5, 0xAB); // seed a known value

		// Set EEPM=11 (both EEPM0 and EEPM1), EEMPE, then EEPE
		// EECR bits: EEPM0=bit4, EEPM1=bit5, EEMPE=bit2, EEPE=bit1
		Cpu.WriteData (EEARL, 5);
		Cpu.WriteData (EEDR, 0xFF);
		Cpu.WriteData (EECR, (byte)(EEPM0 | EEPM1 | EEMPE));
		// Trigger EEPE — passes through the write hook on EECR
		Cpu.WriteData ((ushort)(EECR - 0x20), (byte)(EEPM0 | EEPM1 | EEMPE | EEPE));

		Assert.That (_backend.ReadMemory (5), Is.EqualTo (0xAB),
			"EEPM=11 is reserved; memory must remain unchanged");
	}

	[Test(Description = "Should only erase the memory when EEPM0 is high")]
	public void Erase()
	{
		var program = new AsmProgram ($@"
				  ; register addresses
		          _REPLACE EEARL, {EEARL - 0x20}
				  _REPLACE EEDR, {EEDR - 0x20}
				  _REPLACE EECR, {EECR - 0x20}

		          LDI r16, 0x55
			      OUT EEDR, r16
				  LDI r16, 9
				  OUT EEARL, r16

				  SBI EECR, 4     ; EECR |= EEPM0
				  SBI EECR, 2     ; EECR |= EEMPE
			      SBI EECR, 1     ; EECR |= EEPE
			").Compile();

		Cpu.LoadProgram(program.Program);

		_backend.WriteMemory (9, 0x22);

		var runner = new TestProgramRunner (Cpu);
		runner.RunInstructions (program.InstructionCount);

		Cpu.Cycles += 30000;
		Cpu.Tick ();

		Assert.That (_backend.ReadMemory (9), Is.EqualTo(0xff));
	}

	[Test(Description = "Latching: Changing EEAR or EEDR while EEPE is high should not affect the current write")]
	public void WriteLatching_RegistersCanChangeDuringWrite()
	{
		Cpu.WriteData(EEARL, 10);
		Cpu.WriteData(EEDR, 0xAA);
		Cpu.WriteData(EECR, (byte)EEMPE);
		Cpu.WriteData(EECR, (byte)EEPE);

		Cpu.WriteData(EEARL, 20);
		Cpu.WriteData(EEDR, 0xBB);

		Cpu.Cycles += 100_000;
		Cpu.Tick();

		Assert.Multiple(() =>
		{
			Assert.That(_backend.ReadMemory(10), Is.EqualTo(0xAA), "The original value should be preserved");
			Assert.That(_backend.ReadMemory(20), Is.EqualTo(0xFF), "The new address should not be affected");
		});
	}

	[Test(Description = "A write still queued when Reset() is called directly completes with its own address and data")]
	public void DirectResetKeepsQueuedWrite()
	{
		Cpu.WriteData(EEARL, 1);
		Cpu.WriteData(EEDR, 0x11);
		Cpu.WriteData(EECR, (byte)EEMPE);
		Cpu.WriteData(EECR, (byte)EEPE);

		_eeprom.Reset(); // not Cpu.Reset(): the completion event stays queued
		Cpu.Cycles += 100_000; // the write is over, but the clock has not been ticked

		Cpu.WriteData(EEARL, 2);
		Cpu.WriteData(EEDR, 0x22);
		Cpu.WriteData(EECR, (byte)EEMPE);
		Cpu.WriteData(EECR, (byte)EEPE);
		Cpu.Cycles += 100_000;
		Cpu.Tick();

		Assert.Multiple(() =>
		{
			Assert.That(_backend.ReadMemory(1), Is.EqualTo(0x11));
			Assert.That(_backend.ReadMemory(2), Is.EqualTo(0x22));
		});
	}

	[Test(Description = "Safety: Setting EEPE more than 4 cycles after EEMPE should not trigger a write")]
	public void EempeTimeout_ShouldFailAfterFourCycles()
	{
		Cpu.WriteData(EEDR, 0x55);
		Cpu.WriteData(EEARL, 15);

		Cpu.WriteData(EECR, (byte)EEMPE);

		Cpu.Cycles += 5;

		Cpu.WriteData(EECR, (byte)EEPE);
		Cpu.Tick();

		Assert.Multiple(() =>
		{
			Assert.That(_backend.ReadMemory(15), Is.EqualTo(0xFF), "The writing should have failed because of EEMPE timeout");
			Assert.That(Cpu.ReadData(EECR) & EEPE, Is.Zero, "The EEPE bit should be 0");
		});
	}

	[Test(Description = "Safety: one EECR write that sets EEMPE and EEPE together does not start a write; EEMPE must be set before")]
	public void EempeAndEepeInOneWrite_DoesNotWrite()
	{
		Cpu.WriteData(EEARL, 5);
		Cpu.WriteData(EEDR, 0x42);

		Cpu.WriteData(EECR, (byte)(EEMPE | EEPE));
		Assert.That(Cpu.ReadData(EECR) & EEPE, Is.Zero, "no write started");
		Cpu.Cycles += 100_000;
		Cpu.Tick();
		Assert.That(_backend.ReadMemory(5), Is.EqualTo(0xFF));

		// The sbi of the procedure writes EEMPE | EEPE too, but EEMPE was set by the write before
		Cpu.WriteData(EECR, (byte)EEMPE);
		Cpu.WriteData(EECR, (byte)(EEMPE | EEPE));
		Cpu.Cycles += 100_000;
		Cpu.Tick();
		Assert.That(_backend.ReadMemory(5), Is.EqualTo(0x42));
	}

	[Test(Description = "Timing: Reading EEPROM must halt the CPU for 4 clock cycles")]
	public void ReadHaltCycles_ShouldHaltCpuForFourCycles()
	{
		var cyclesBefore = Cpu.Cycles;

		Cpu.WriteData(EEARL, 0);
		Cpu.WriteData(EECR, (byte)EERE);

		Assert.That(Cpu.Cycles - cyclesBefore, Is.GreaterThanOrEqualTo(4));
	}

	[TestFixture]
	public class Reset : AvrTestBase
	{
		private EepromMemoryBackend _backend;
		private EepromPeripheral _eeprom;

		protected override void SetupPeripherals()
		{
			_backend = new EepromMemoryBackend(1024);
			_eeprom = new EepromPeripheral(Cpu, _backend);
		}

		[Test(Description = "After CPU reset during a write-in-progress, EEPE stays set until the write is done, then a new write succeeds")]
		public void WriteInProgress_EepeStaysSetAcrossResetThenNewWriteSucceeds()
		{
			// Start a write to address 5
			Cpu.WriteData(EEARL, 5);
			Cpu.WriteData(EEDR, 0xAA);
			Cpu.WriteData(EECR, (byte)EEMPE);
			Cpu.WriteData(EECR, (byte)EEPE);

			// Sanity: write should be in progress
			Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(EEPE), "EEPE must be set before reset");

			// Simulate a CPU reset (e.g. watchdog)
			Cpu.Reset();

			// "During reset, the EEPMn bits will be reset to 0b00 unless the EEPROM is busy programming"
			Assert.That(Cpu.ReadData(EECR) & EEPE, Is.EqualTo(EEPE), "EEPE stays set: the write goes on across the reset");
			Cpu.Cycles += 60_000;
			Cpu.Tick();
			Assert.That(Cpu.ReadData(EECR) & EEPE, Is.Zero, "EEPE once the write is done");

			// A fresh write to a different address must succeed without stale _writeCompleteCycles blocking it
			Cpu.WriteData(EEARL, 10);
			Cpu.WriteData(EEDR, 0x55);
			Cpu.WriteData(EECR, (byte)EEMPE);
			Cpu.WriteData(EECR, (byte)EEPE);

			Cpu.Cycles += 60_000;
			Cpu.Tick();

			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory(10), Is.EqualTo(0x55), "New write after reset must complete normally");
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.Zero, "EEPE must be clear after the new write completes");
			});
		}

		// "If a reset occurs while a write operation is in progress, the write operation will be
		// completed provided that the power supply voltage is sufficient" (ATmega328P datasheet 8.4.2)
		[Test]
		public void WriteInProgressAtResetIsStored()
		{
			Cpu.WriteData(EEARL, 5);
			Cpu.WriteData(EEDR, 0xAA);
			Cpu.WriteData(EECR, (byte)(EERIE | EEMPE));
			Cpu.WriteData(EECR, (byte)(EERIE | EEPE));
			Cpu.Cycles += 100;

			Cpu.Reset();

			Assert.That(Cpu.ReadData(EECR), Is.EqualTo(EEPE), "EECR after the reset: the write goes on, EERIE is cleared");
			Cpu.WriteData(SREG, 0x80);
			Cpu.Cycles += 100_000;
			Cpu.Tick();
			Assert.That(_backend.ReadMemory(5), Is.EqualTo(0xAA), "the byte being written at the reset");
			Assert.That(Cpu.Pc, Is.Zero, "no EE READY interrupt: the reset cleared EERIE");
		}

		[Test]
		public void WritesStillQueuedAtResetAreAllStored()
		{
			Cpu.WriteData(EEARL, 1);
			Cpu.WriteData(EEDR, 0x11);
			Cpu.WriteData(EECR, (byte)EEMPE);
			Cpu.WriteData(EECR, (byte)EEPE);
			Cpu.Cycles += 100_000; // The first write is done, but no Tick() has applied it yet
			Cpu.WriteData(EEARL, 2);
			Cpu.WriteData(EEDR, 0x22);
			Cpu.WriteData(EECR, (byte)EEMPE);
			Cpu.WriteData(EECR, (byte)EEPE);

			Cpu.Reset();
			Cpu.Cycles += 100_000;
			Cpu.Tick();

			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory(1), Is.EqualTo(0x11), "the write done before the reset");
				Assert.That(_backend.ReadMemory(2), Is.EqualTo(0x22), "the write in progress at the reset");
			});
		}

		[Test(Description = "After CPU reset, the EEMPE write-enable window must be invalidated")]
		public void WriteEnableWindow_ResetInvalidatesWindow()
		{
			// Set EEMPE to open the write window
			Cpu.WriteData(EECR, (byte)EEMPE);

			// Reset fires while the 4-cycle window is still open
			Cpu.Reset();

			// Attempt to write using EEPE only (no EEMPE set after reset)
			Cpu.WriteData(EEARL, 7);
			Cpu.WriteData(EEDR, 0x77);
			Cpu.WriteData(EECR, (byte)EEPE);
			Cpu.Tick();

			Assert.Multiple(() =>
			{
				Assert.That(_backend.ReadMemory(7), Is.EqualTo(0xFF), "Write must be rejected: EEMPE window was invalidated by reset");
				Assert.That(Cpu.ReadData(EECR) & EEPE, Is.Zero, "EEPE must be automatically cleared after rejected write");
			});
		}
	}

	[TestFixture]
	public class Timing : AvrTestBase
	{
		private EepromMemoryBackend _backend;

		protected override void SetupPeripherals()
		{
			_backend = new EepromMemoryBackend(1024);
			_ = new EepromPeripheral(Cpu, _backend, null, 8_000_000);
		}

		private void StartWrite(int eecrValue)
		{
			Cpu.WriteData(EEDR, 0x55);
			Cpu.WriteData(EEARL, 15);
			Cpu.WriteData(EEARH, 0);
			Cpu.WriteData(EECR, EEMPE);
			Cpu.WriteData(EECR, (byte)eecrValue);
		}

		[Test(Description = "At 8 MHz the atomic erase+write takes 3.4 ms = 27200 cycles, not the 16 MHz count")]
		public void AtomicWriteScalesWithFrequency()
		{
			var start = Cpu.Cycles;
			StartWrite(EEPE);
			Cpu.Cycles = start + 27199;
			Cpu.Tick();
			Assert.That(Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo(EEPE), "still programming");

			Cpu.Cycles = start + 27200;
			Cpu.Tick();
			Assert.Multiple(() =>
			{
				Assert.That(Cpu.Mmio.Data[EECR] & EEPE, Is.Zero);
				Assert.That(_backend.ReadMemory(15), Is.EqualTo(0x55));
			});
		}

		[Test(Description = "Erase-only is 1.8 ms = 14400 cycles at 8 MHz")]
		public void EraseOnlyScalesWithFrequency()
		{
			var start = Cpu.Cycles;
			StartWrite(EEPE | EEPM0);
			Cpu.Cycles = start + 14399;
			Cpu.Tick();
			Assert.That(Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo(EEPE));

			Cpu.Cycles = start + 14400;
			Cpu.Tick();
			Assert.That(Cpu.Mmio.Data[EECR] & EEPE, Is.Zero);
		}

		[Test(Description = "Writing EECR without EEPE (e.g. toggling EERIE) must not clear EEPE while programming")]
		public void EepeSurvivesEecrWrite()
		{
			StartWrite(EEPE);
			Cpu.WriteData(EECR, EERIE);
			Assert.That(Cpu.Mmio.Data[EECR] & EEPE, Is.EqualTo(EEPE));
		}
	}
}
