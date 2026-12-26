using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// ATmega2560 (2549Q) chapter 17 on the Mega preset, where the analog comparator and the system clock prescaler are
/// needed: the ACIC switch and the ACO path into Timer/Counter1's capture unit (17.6, 17.6.1), and the clock the noise
/// canceler counts in when CLKPR divides the oscillator (17.6.2 against 17.11.5).
/// </summary>
[TestFixture]
public class Mega2560Timer1ComparatorCaptureAndNoiseCancelerClockTests
{
	private const int Acsr = 0x50;
	private const int Tifr1 = 0x36;
	private const int Tccr1B = 0x81;

	private static void Step (ArduinoMegaSimulation mega, int cycles = 1)
	{
		for (var i = 0; i < cycles; i++) {
			mega.Cpu.Cycles++;
			mega.Cpu.Tick ();
		}
	}

	[Test (Description = "17.6.1: \"Timer/Counter1 can alternatively use the analog comparator output as trigger source for the input " +
	                     "capture unit. The Analog Comparator is selected as trigger source by setting the analog Comparator Input " +
	                     "Capture (ACIC) bit\"; \"Be aware that changing trigger source can trigger a capture\": with ICES1 set, ICP1 " +
	                     "low and ACO high, setting ACIC captures (ICF1), and an ICP1 edge afterwards captures nothing")]
	public void AcicSwitchToAHighAcoCapturesAndIcp1IsThenIgnored ()
	{
		var mega = new ArduinoMegaSimulation ();
		mega.Cpu.WriteData (Tccr1B, 0x41);
		mega.Comparator.Ain0Volts = 1.0;
		Step (mega, 20);
		var before = mega.Data[Tifr1] & 0x20;
		mega.Cpu.WriteData (Acsr, 0x04);
		Step (mega, 10);
		var switched = mega.Data[Tifr1] & 0x20;
		mega.Cpu.WriteData (Tifr1, 0x20);
		mega.PortD.SetPinValue (4, true);
		Step (mega, 20);
		Assert.Multiple (() => {
			Assert.That (mega.Data[Acsr] & 0x20, Is.EqualTo (0x20), "ACO high");
			Assert.That (before, Is.Zero, "no capture before the switch");
			Assert.That (switched, Is.EqualTo (0x20), "the switch captured");
			Assert.That (mega.Data[Tifr1] & 0x20, Is.Zero, "ICP1 ignored while ACIC is set");
		});
	}

	[TestCase (false, 2)]
	[TestCase (true, 6)]
	[Description ("17.6.1: \"Both the Input Capture Pin (ICPn) and the Analog Comparator output (ACO) inputs are sampled using the " +
	              "same technique as for the Tn pin. The edge detector is also identical. However, when the noise canceler is " +
	              "enabled, additional logic is inserted before the edge detector, which increases the delay by four system clock " +
	              "cycles\"; ACO itself is the synchronised comparator output (25.2.2 ACO, \"The synchronization introduces a delay " +
	              "of 1 - 2 clock cycles\"), which stands for the pin synchroniser: ICF1 rises two cycles after ACO reads one (the " +
	              "edge detector of Figure 18-1), six with ICNC1")]
	public void AcoCaptureFollowsAcoByTheEdgeDetectorAndTheNoiseCanceler (bool icnc, int delay)
	{
		var mega = new ArduinoMegaSimulation ();
		mega.Cpu.WriteData (Acsr, 0x04);
		mega.Cpu.WriteData (Tccr1B, (byte)(icnc ? 0xc1 : 0x41));
		Step (mega, 20);
		mega.Comparator.Ain0Volts = 1.0;
		ulong aco = 0, icf = 0;
		for (var i = 0; i < 40 && icf == 0; i++) {
			Step (mega);
			if (aco == 0 && (mega.Cpu.ReadData (Acsr) & 0x20) != 0) aco = mega.Cpu.Cycles;
			if ((mega.Data[Tifr1] & 0x20) != 0) icf = mega.Cpu.Cycles;
		}
		Assert.That (aco != 0 && icf != 0, Is.True, "ACO and ICF1 both rose");
		Assert.That ((int)(icf - aco), Is.EqualTo (delay));
	}

	[TestCase (false)]
	[TestCase (true)]
	[Description ("17.6.2: \"When enabled the noise canceler introduces additional four system clock cycles of delay\", \"The noise " +
	              "canceler uses the system clock\" (17.6.1 too: \"four system clock cycles\"), where 17.11.5 ICNCn says \"delayed by " +
	              "four Oscillator cycles\". With CLKPR dividing the oscillator by 2 the delay stays four system clock cycles: PD4 " +
	              "(ICP1) raised by OUT in C, ICF1 by IN clear in C + 7 and set in C + 8, as without the division")]
	public void NoiseCancelerCountsSystemClocksUnderClkpr (bool divided)
	{
		var mega = new ArduinoMegaSimulation ();
		mega.WithAsm ((divided ? "ldi r16, 0x80\nsts 0x61, r16\nldi r16, 0x01\nsts 0x61, r16\n" : "") + @"
            ldi r16, 0x10
            out 0x0A, r16
            ldi r16, 0xC1
            sts 0x81, r16
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            nop
            ldi r18, 0x10
            ldi r19, 0xFF
            out 0x16, r19
            nop
            out 0x0B, r18
            nop
            nop
            nop
            nop
            nop
            nop
            in r20, 0x16
            in r21, 0x16
            break
        ");
		mega.RunToBreak ();
		Assert.Multiple (() => {
			Assert.That (mega.Data[0x61] & 0x0f, Is.EqualTo (divided ? 1 : 0), "CLKPS");
			Assert.That (new[] { mega.Data[20] & 0x20, mega.Data[21] & 0x20 }, Is.EqualTo (new[] { 0, 0x20 }), "ICF1 in C + 7 and C + 8");
		});
	}
}
