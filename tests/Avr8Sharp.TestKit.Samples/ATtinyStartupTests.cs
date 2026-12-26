using Avr8Sharp.TestKit;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>
/// Compiled C on the small ATtiny presets. The ATtiny13 and ATtiny24 have an 8-bit stack pointer:
/// avr-gcc's startup code for them writes SPL only, so the reset value of SPH has to be right.
/// </summary>
[TestFixture]
public class ATtinyStartupTests
{
    // avr-gcc 8.5 -Os: DDRB = 1; for (;;) toggle(1);  with  noinline toggle(n) { PORTB ^= n; }
    private const string ToggleAttiny13 = """
        :1000000009C00EC00DC00CC00BC00AC009C008C09A
        :1000100007C006C011241FBECFE9CDBF07D00AC05C
        :10002000EFCF98B381E0892788BB089581E087BB33
        :08003000F8DFFECFF894FFCFCA
        :00000001FF
        """;

    private const string ToggleAttiny24 = """
        :1000000010C015C014C013C012C011C010C00FC062
        :100010000EC00DC00CC00BC00AC009C008C007C08C
        :1000200006C011241FBECFEDCDBF07D00AC0E8CF58
        :1000300098B381E0892788BB089581E087BBF8DF0A
        :06004000FECFF894FFCF93
        :00000001FF
        """;

    [Test]
    public void ATtiny13_CompiledCWithACall_Runs()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(ToggleAttiny13);
        var toggles = 0;
        tiny.PortB.AddListener((_, _) => toggles++);

        tiny.RunCycles(2000);

        Assert.That(toggles, Is.GreaterThan(100));
        Assert.That(tiny.Cpu.Sp, Is.InRange(0x9D, 0x9F));   // RAMEND is 0x9F
    }

    [Test]
    public void ATtiny24_CompiledCWithACall_Runs()
    {
        var tiny = ATtinyX4Simulation.ATtiny24();
        tiny.WithHex(ToggleAttiny24);
        var toggles = 0;
        tiny.PortB.AddListener((_, _) => toggles++);

        tiny.RunCycles(2000);

        Assert.That(toggles, Is.GreaterThan(100));
        Assert.That(tiny.Cpu.Sp, Is.InRange(0xDD, 0xDF));   // RAMEND is 0xDF
    }

    // avr-gcc 8.5 -Os, -DNO_SIGROW for the ATtiny13A, which has no RSIG:
    //   #include <avr/io.h>
    //   #include <avr/boot.h>
    //   #if !defined(SIGRD) && defined(RSIG)
    //   #define SIGRD RSIG
    //   #endif
    //   int main(void) {
    //       volatile uint8_t *out = (volatile uint8_t *)0x60;
    //   #ifndef NO_SIGROW
    //       out[0] = boot_signature_byte_get(0); out[1] = boot_signature_byte_get(2);
    //       out[2] = boot_signature_byte_get(4); out[3] = boot_signature_byte_get(1);
    //   #endif
    //       out[4] = boot_lock_fuse_bits_get(GET_LOW_FUSE_BITS);
    //       out[5] = boot_lock_fuse_bits_get(GET_HIGH_FUSE_BITS);
    //       out[6] = OSCCAL; out[7] = CLKPR; out[8] = 0xAA;
    //       for (;;) ;
    //   }
    private const string ConfigAttiny24 = """
        :1000000010C015C014C013C012C011C010C00FC062
        :100010000EC00DC00CC00BC00AC009C008C007C08C
        :1000200006C011241FBECFEDCDBF02D037C0E8CF30
        :1000300081E230E020E0F9018093570094919093A1
        :100040006000E2E0F0E080935700E491E09361000B
        :10005000E4E0F0E080935700E491E0936200E1E097
        :10006000F0E08093570084918093630089E0F90168
        :1000700080935700249120936400E3E0F0E08093A4
        :10008000570084918093650081B78093660086B5A0
        :10009000809367008AEA80936800FFCFF894FFCFCF
        :00000001FF
        """;

    private const string ConfigAttiny44 = """
        :1000000010C017C016C015C014C013C012C011C054
        :1000100010C00FC00EC00DC00CC00BC00AC009C07C
        :1000200008C011241FBECFE5D1E0DEBFCDBF02D096
        :1000300037C0E6CF81E230E020E0F901809357003D
        :10004000949190936000E2E0F0E080935700E49197
        :10005000E0936100E4E0F0E080935700E491E093E6
        :100060006200E1E0F0E080935700849180936300A8
        :1000700089E0F90180935700249120936400E3E024
        :10008000F0E08093570084918093650081B780935E
        :10009000660086B5809367008AEA80936800FFCF88
        :0400A000F894FFCF02
        :00000001FF
        """;

    private const string ConfigAttiny84 = """
        :1000000010C017C016C015C014C013C012C011C054
        :1000100010C00FC00EC00DC00CC00BC00AC009C07C
        :1000200008C011241FBECFE5D2E0DEBFCDBF02D095
        :1000300037C0E6CF81E230E020E0F901809357003D
        :10004000949190936000E2E0F0E080935700E49197
        :10005000E0936100E4E0F0E080935700E491E093E6
        :100060006200E1E0F0E080935700849180936300A8
        :1000700089E0F90180935700249120936400E3E024
        :10008000F0E08093570084918093650081B780935E
        :10009000660086B5809367008AEA80936800FFCF88
        :0400A000F894FFCF02
        :00000001FF
        """;

    private const string ConfigAttiny13 = """
        :1000000009C00EC00DC00CC00BC00AC009C008C09A
        :1000100007C006C011241FBECFE9CDBF02D01AC051
        :10002000EFCF89E0F0E0E0E080935700E491E093C7
        :100030006400E3E0F0E080935700849180936500D2
        :1000400081B78093660086B5809367008AEA8093C3
        :080050006800FFCFF894FFCF18
        :00000001FF
        """;

    private static IEnumerable<TestCaseData> X4Chips()
    {
        yield return new TestCaseData(ATtinyX4Simulation.ATtiny24(), ConfigAttiny24, (byte)0x91, (byte)0x0B).SetArgDisplayNames("ATtiny24");
        yield return new TestCaseData(ATtinyX4Simulation.ATtiny44(), ConfigAttiny44, (byte)0x92, (byte)0x07).SetArgDisplayNames("ATtiny44");
        yield return new TestCaseData(ATtinyX4Simulation.ATtiny84(), ConfigAttiny84, (byte)0x93, (byte)0x0C).SetArgDisplayNames("ATtiny84");
    }

    [TestCaseSource(nameof(X4Chips))]
    [Description("avr/boot.h reads the signature of the chip the preset is built for, its fuses, and OSCCAL loaded from the calibration byte")]
    public void ATtinyX4_ReadsItsSignatureAndFuses(ATtinyX4Simulation tiny, string hex, byte signature1, byte signature2)
    {
        tiny.WithHex(hex);

        tiny.RunUntilMs(s => s.Data[0x68] == 0xAA, 1);

        Assert.That(Enumerable.Range(0x60, 8).Select(a => tiny.Data[a]),
            Is.EqualTo(new byte[] { 0x1E, signature1, signature2, 0x80, 0xE2, 0xDF, 0x80, 0x00 }),
            "signature, calibration byte, low fuse, high fuse, OSCCAL, CLKPR");
    }

    [Test]
    [Description("The factory low fuse 0x62 programs CKDIV8: CLKPR starts at division factor 8 and the chip runs at 1 MHz")]
    public void ATtiny84_FactoryLowFuse_DividesTheClockBy8()
    {
        var tiny = ATtinyX4Simulation.ATtiny84();
        tiny.SelfProgramming.LowFuse = 0x62;
        tiny.WithHex(ConfigAttiny84);

        tiny.RunUntilMs(s => s.Data[0x68] == 0xAA, 1);

        Assert.Multiple(() =>
        {
            Assert.That(tiny.Data[0x64], Is.EqualTo(0x62));
            Assert.That(tiny.Data[0x67], Is.EqualTo(0x03), "CLKPS = 0011");
            Assert.That(tiny.Clock!.Frequency, Is.EqualTo(1_000_000));
        });
    }

    [Test]
    [Description("The ATtiny13A reads its fuses through RFLB; OSCCAL holds the 9.6 MHz calibration byte")]
    public void ATtiny13_ReadsItsFuses()
    {
        var tiny = new ATtiny13Simulation();
        tiny.WithHex(ConfigAttiny13);

        tiny.RunUntilMs(s => s.Data[0x68] == 0xAA, 1);

        Assert.That(Enumerable.Range(0x64, 4).Select(a => tiny.Data[a]),
            Is.EqualTo(new byte[] { 0x7A, 0xFF, 0x58, 0x00 }), "low fuse, high fuse, OSCCAL (seven bits on this part), CLKPR");
    }
}
