using AVR8Sharp.Core.Peripherals;
using AVR8Sharp.Core.Utils;

namespace AVR8Sharp.Core;

public class AvrBuilder (AvrRunner @base, int flashSize = 0x8000)
{
	AvrRunner _runner = @base;
	// Nothing has used the runner yet, so WithRamStart can build it again with the data space ending at RAMEND
	bool _fresh = true;
	// The SRAM size Create was given; -1 for a builder made around a runner
	int _ramSize = -1;
	readonly int _flashSize = flashSize;

	AvrRunner Base
	{
		get
		{
			_fresh = false;
			return _runner;
		}
	}

	public static AvrBuilder Create (int flashSize = 0x8000, int ramSize = 8192)
	{
		return new AvrBuilder (new AvrRunner (AvrRunner.ErasedFlash (flashSize), ramSize), flashSize) { _ramSize = ramSize };
	}
	
	/// <summary>
	/// Sets the chip's first SRAM address (see <see cref="Cpu.RamStart"/>). Called right after <see cref="Create"/>, it
	/// also ends the data space at the last SRAM byte, as on the presets, so that an access beyond it stops the run;
	/// called later, or on a builder made around a runner, it only moves <see cref="Cpu.RamStart"/> and RAMEND.
	/// </summary>
	public AvrBuilder WithRamStart (int ramStart)
	{
		if (_fresh && _ramSize >= 0 && ramStart >= 0x60)
			_runner = new AvrRunner (AvrRunner.ErasedFlash (_flashSize), _ramSize, ramStart);
		else
			Base.Cpu.RamStart = ramStart;
		return this;
	}

	public AvrBuilder SetSpeed(uint speed)
	{
		Base.SetSpeed (speed);
		return this;
	}
	
	public AvrBuilder SetWorkUnitCycles(int cycles)
	{
		Base.SetWorkUnitCycles (cycles);
		return this;
	}
	
	public AvrBuilder SetHex (string hex)
	{
		Base.LoadHex (hex);
		return this;
	}
	
	public AvrBuilder AddGpioPort(GpioPortConfig config, out GpioPort port)
	{
		port = new GpioPort (Base.Cpu, config);
		return this;
	}
	
	public AvrBuilder AddTimer(TimerConfig config, out TimerPeripheral timer)
	{
		timer = new TimerPeripheral (Base.Cpu, config);
		return this;
	}
	
	public AvrBuilder AddUsart(UsartConfig config, out UsartPeripheral usart)
	{
		usart = new UsartPeripheral (Base.Cpu, config, Base.Speed);
		return this;
	}
	
	public AvrBuilder AddUsi(GpioPort portObj, int portPin, int dataPin, int clockPin, out UsiPeripheral usi)
	{
		usi = new UsiPeripheral (Base.Cpu, portObj, portPin, dataPin, clockPin);
		return this;
	}

	/// <summary>Adds the USI of <paramref name="config"/>; its port must exist. Give Timer/Counter0 for its compare match clock.</summary>
	public AvrBuilder AddUsi(UsiConfig config, out UsiPeripheral usi, TimerPeripheral? timer0 = null)
	{
		usi = new UsiPeripheral (Base.Cpu, config, timer0);
		return this;
	}
	
	public AvrBuilder AddSpi(SpiConfig config, out SpiPeripheral spi)
	{
		spi = new SpiPeripheral (Base.Cpu, config, Base.Speed);
		return this;
	}
	
	public AvrBuilder AddTwi(TwiConfig config, out TwiPeripheral twim)
	{
		twim = new TwiPeripheral (Base.Cpu, config, Base.Speed);
		return this;
	}
	
	public AvrBuilder AddEeprom(EepromConfig config, IEepromBackend backend, out EepromPeripheral eeprom)
	{
		eeprom = new EepromPeripheral (Base.Cpu, backend, config, Base.Speed);
		return this;
	}
	
	public AvrBuilder AddAdc(AdcConfig config, out AdcPeripheral adc)
	{
		adc = new AdcPeripheral (Base.Cpu, config);
		return this;
	}
	
	/// <summary>
	/// Adds the system clock prescaler (CLKPR). The runner's <see cref="AvrRunner.Speed"/> follows it, so a
	/// host that converts time to cycles with it keeps the right pace when the firmware divides the clock.
	/// </summary>
	public AvrBuilder AddClock(ClockConfig config, out ClockPeripheral clock)
	{
		clock = new ClockPeripheral (Base.Cpu, Base.Speed, config);
		clock.FrequencyChanged += Base.SetSpeed;
		return this;
	}

	public AvrBuilder AddWatchdog(WatchdogConfig config, ClockPeripheral clock, out WatchdogPeripheral watchdog)
	{
		watchdog = new WatchdogPeripheral (Base.Cpu, config, clock);
		return this;
	}

	/// <summary>Masks writes to each register of <paramref name="table"/> to the bits it has, e.g. <see cref="ReservedBits.ATmega328P"/>.</summary>
	public AvrBuilder WithReservedBits((ushort Address, string Name, byte Bits)[] table)
	{
		ReservedBits.Apply (Base.Cpu.Mmio, table);
		return this;
	}

	public AvrBuilder UseLutDecoder()
	{
		Base.SetDecoder(DecoderType.Lut);
		return this;
	}

	public AvrBuilder UseNativeLutDecoder()
	{
		Base.SetDecoder(DecoderType.NativeLut);
		return this;
	}

	public AvrBuilder UseSwitchDecoder()
	{
		Base.SetDecoder(DecoderType.Switch);
		return this;
	}
	
	public AvrRunner Build()
	{
		return Base;
	}
}
