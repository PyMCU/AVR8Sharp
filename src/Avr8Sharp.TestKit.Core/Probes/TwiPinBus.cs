using AVR8Sharp.Core.Peripherals;

namespace Avr8Sharp.TestKit.Probes;

/// <summary>
/// The two lines of an I2C bus shared by the pins of several chips, for a TWI or USI that runs on its
/// pins. Each line is the wired AND of what the chips pull: low while any of them pulls it low, high
/// from the pull-up resistors otherwise.
/// <code>
/// var bus = new TwiPinBus();
/// bus.Attach(master.PortC, sda: 4, scl: 5);
/// bus.Attach(slave.PortC, sda: 4, scl: 5);
/// </code>
/// Every chip sees a change at once, so step the chips in slices short against a bit of the bus.
/// </summary>
public sealed class TwiPinBus
{
    private readonly List<(GpioPort Port, byte Sda, byte Scl)> _pins = new();
    private bool _updating;
    private bool _again;

    /// <summary>The level of the data line.</summary>
    public bool Sda { get; private set; } = true;

    /// <summary>The level of the clock line.</summary>
    public bool Scl { get; private set; } = true;

    /// <summary>Connects two pins of a port to the lines. The pins read the bus from then on.</summary>
    public void Attach(GpioPort port, byte sda, byte scl)
    {
        _pins.Add((port, sda, scl));
        port.SetPinValue(sda, Sda);
        port.SetPinValue(scl, Scl);
        port.AddListener((_, _) => Update());
        Update();
    }

    private void Update()
    {
        // Giving a pin its level calls the listeners again: one pass at a time, repeated until nothing moves
        if (_updating)
        {
            _again = true;
            return;
        }
        _updating = true;
        do
        {
            _again = false;
            var sda = true;
            var scl = true;
            foreach (var (port, sdaPin, sclPin) in _pins)
            {
                sda &= port.GetPinState(sdaPin) != PinState.Low;
                scl &= port.GetPinState(sclPin) != PinState.Low;
            }
            // A falling SCL goes first and a rising one last, so that SDA moves while SCL is low
            if (!scl && Scl) SetScl(false);
            if (sda != Sda)
            {
                Sda = sda;
                foreach (var (port, sdaPin, _) in _pins) port.SetPinValue(sdaPin, sda);
            }
            if (scl && !Scl) SetScl(true);
        } while (_again);
        _updating = false;
    }

    private void SetScl(bool level)
    {
        Scl = level;
        foreach (var (port, _, sclPin) in _pins) port.SetPinValue(sclPin, level);
    }
}
