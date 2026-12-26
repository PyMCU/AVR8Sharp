using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Two Unos running Arduino's Wire library, wired SDA (PC4) to SDA and SCL (PC5) to SCL: the bus exists only on
/// the pins. Firmware/twi_pins_master.hex and Firmware/twi_pins_slave.hex are built from the sketches below with
/// the Arduino AVR core 1.8.6 and avr-gcc 8.5 for the Uno.
/// </summary>
/// <remarks>
/// twi_pins_master.ino, after <c>Serial.begin(115200); delay(50); Wire.begin();</c>, at 100 kHz and at 400 kHz:
/// <code>
///   Wire.setClock(hz);
///   Wire.beginTransmission(0x42); Wire.write(tag); Wire.write(0x22);
///   check(F("write"), Wire.endTransmission(), 0);                                    delay(20);
///   Wire.beginTransmission(0x42); Wire.write(0x75);
///   check(F("write_repeated_start"), Wire.endTransmission(false), 0);
///   check(F("request_count"), Wire.requestFrom((uint8_t)0x42, (uint8_t)4), 4);       // prints READ and the bytes
///   delay(20);
///   Wire.beginTransmission(0x50); Wire.write(1);
///   check(F("absent_address_nack"), Wire.endTransmission(), 2);
///   check(F("request_absent_zero"), Wire.requestFrom((uint8_t)0x50, (uint8_t)2), 0); delay(20);
///   Wire.beginTransmission(0x00); Wire.write(0x99);
///   check(F("general_call"), Wire.endTransmission(), 0);                             delay(20);
/// </code>
/// with tag 0x11, then 0x33; then "FAILURES n" and "DONE".
/// twi_pins_slave.ino:
/// <code>
///   void onReceive(int count) { receiveCalls++; while (Wire.available() &amp;&amp; rxCount &lt; sizeof rx) rx[rxCount++] = Wire.read(); }
///   void onRequest(void) {
///     requests++;
///     delayMicroseconds(200);                                  // SCL held low inside the TWI interrupt
///     uint8_t reply[4] = { (uint8_t)(0xA0 + requests), 0xB1, 0xC2, 0xD3 };
///     Wire.write(reply, sizeof reply);
///   }
///   setup: Serial.begin(115200); Wire.begin(0x42); TWAR |= _BV(TWGCE); Wire.onReceive(onReceive);
///          Wire.onRequest(onRequest); Serial.println(F("READY"));
///   loop:  Serial.flush(); set_sleep_mode(SLEEP_MODE_PWR_DOWN); sleep_mode(); wakes++; delay(10);
///          prints "WAKE n", then "RX calls=n bytes=.." when onReceive ran and "REQ n" when onRequest ran.
/// </code>
/// </remarks>
[TestFixture]
public class TwiPinsFirmwareTests
{
    const byte SDA = 4;
    const byte SCL = 5;

    /// <summary>Each line is the wired AND of what the chips pull, high from the pull-up resistors otherwise.</summary>
    private sealed class Bus
    {
        private readonly List<GpioPort> _ports = new();
        private bool _sda = true;
        private bool _scl = true;
        private bool _updating;
        private bool _again;

        public int SclFalls;

        public void Attach(GpioPort port)
        {
            _ports.Add(port);
            port.SetPinValue(SDA, true);
            port.SetPinValue(SCL, true);
            port.AddListener((_, _) => Update());
        }

        private void Update()
        {
            if (_updating)
            {
                _again = true;
                return;
            }
            _updating = true;
            do
            {
                _again = false;
                var sda = _ports.All(p => p.GetPinState(SDA) != PinState.Low);
                var scl = _ports.All(p => p.GetPinState(SCL) != PinState.Low);
                // A falling SCL goes first and a rising one last, so that SDA moves while SCL is low
                if (!scl && _scl) SetScl(false);
                if (sda != _sda)
                {
                    _sda = sda;
                    foreach (var port in _ports) port.SetPinValue(SDA, sda);
                }
                if (scl && !_scl) SetScl(true);
            } while (_again);
            _updating = false;
        }

        private void SetScl(bool level)
        {
            _scl = level;
            if (!level) SclFalls++;
            foreach (var port in _ports) port.SetPinValue(SCL, level);
        }
    }

    private static string Hex(string name)
        => File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Firmware", name));

    [Test]
    public void Uno_WireMasterAndWireSlave_OnThePins()
    {
        var master = new ArduinoUnoSimulation();
        var slave = new ArduinoUnoSimulation();
        master.WithHex(Hex("twi_pins_master.hex"));
        slave.WithHex(Hex("twi_pins_slave.hex"));
        // No byte-level device: the master reads the bus from its pins
        master.Twi.EventHandler = new NoopTwiEventHandler(master.Twi);
        var bus = new Bus();
        bus.Attach(master.PortC);
        bus.Attach(slave.PortC);
        var scl = new List<(ulong Cycle, bool Level)>();
        master.PortC.AddPinInputListener(SCL, level => scl.Add((master.Cpu.EventCycle, level)));
        // How long the slave holds SCL low each time, on its own clock (an edge from the master may reach it up to a slice late)
        var holds = new List<ulong>();
        ulong holdStart = 0;
        var holding = false;
        slave.PortC.AddListener((_, _) =>
        {
            var low = slave.PortC.GetPinState(SCL) == PinState.Low;
            if (low == holding) return;
            holding = low;
            if (low) holdStart = slave.Cpu.EventCycle;
            else holds.Add(slave.Cpu.EventCycle - holdStart);
        });

        // Each chip sees the other's edges at once, so a slice only shifts the time at which a chip answers
        const long slice = 64;
        var limit = 16_000_000L;
        for (long now = slice; now < limit && !master.Serial.Text.Contains("DONE"); now += slice)
        {
            master.RunCycles(now - (long)master.Cpu.Cycles);
            slave.RunCycles(now - (long)slave.Cpu.Cycles);
        }
        slave.RunMilliseconds(20);

        // SCL rise to rise: 16 + 2 * TWBR cycles, with TWBR = 72 for 100 kHz and 12 for 400 kHz
        var periods = new List<ulong>();
        for (var i = 2; i < scl.Count; i++)
            if (scl[i].Level && scl[i - 2].Level) periods.Add(scl[i].Cycle - scl[i - 2].Cycle);

        var masterLines = master.Serial.Lines;
        var slaveLines = slave.Serial.Lines;
        TestContext.Out.WriteLine(master.Serial.Text);
        TestContext.Out.WriteLine(slave.Serial.Text);
        Assert.Multiple(() =>
        {
            Assert.That(masterLines, Does.Contain("DONE"));
            Assert.That(masterLines, Does.Contain("FAILURES 0"));
            Assert.That(masterLines.Where(l => l.StartsWith("READ")), Is.EqualTo(new[] { "READ A1 B1 C2 D3", "READ A2 B1 C2 D3" }));
            Assert.That(slaveLines.Where(l => l.StartsWith("RX") || l.StartsWith("REQ")), Is.EqualTo(new[]
            {
                "RX calls=1 bytes=11 22 ",
                "RX calls=2 bytes=75 ",
                "REQ 1",
                "RX calls=3 bytes=99 ",
                "RX calls=4 bytes=33 22 ",
                "RX calls=5 bytes=75 ",
                "REQ 2",
                "RX calls=6 bytes=99 ",
            }));
            // Asleep in power-down before each transfer; the absent address does not wake it
            Assert.That(slaveLines.Count(l => l.StartsWith("WAKE")), Is.EqualTo(6));
            Assert.That(periods.Count(p => p == 160), Is.GreaterThan(100), "bits at 100 kHz");
            Assert.That(periods.Count(p => p == 40), Is.GreaterThan(100), "bits at 400 kHz");
            Assert.That(periods.Count(p => p < 40), Is.Zero, "no bit shorter than the bit rate");
            // SCL held through each wake-up from power-down (16K CK of oscillator start-up), and for the 200 us
            // of delayMicroseconds in onRequest
            Assert.That(holds.Count(h => h >= 16384), Is.EqualTo(6), "wake-ups");
            Assert.That(holds.Count(h => h is >= 3200 and < 16384), Is.EqualTo(2), "onRequest stretching the clock");
        });
    }
}
