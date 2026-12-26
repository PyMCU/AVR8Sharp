using AVR8Sharp.Core.Peripherals;
using Avr8Sharp.TestKit.Boards;

namespace Avr8Sharp.TestKit.Samples;

/// <summary>Compiled C on the Arduino Mega that puts a block of data and the heap in external memory.</summary>
[TestFixture]
public class ExternalMemoryFirmwareTests
{
    // avr-gcc 8.5 -Os for the ATmega2560:
    //   void xram(void) __attribute__((naked, used, section(".init3")));
    //   void xram(void) { XMCRA = _BV(SRE) | _BV(SRL2) | _BV(SRL1) | _BV(SRW11) | _BV(SRW10) | _BV(SRW00); }
    //   int main(void) {
    //       uint8_t errors = 0;
    //       volatile uint8_t *block = (volatile uint8_t *)0xC000;   // upper sector, three wait states
    //       for (uint16_t i = 0; i < 0x4000; i++) block[i] = (uint8_t)(i ^ (i >> 8));
    //       for (uint16_t i = 0; i < 0x4000; i++) if (block[i] != (uint8_t)(i ^ (i >> 8))) errors++;
    //       __malloc_heap_start = (char *)0x2200;                    // lower sector, one wait state
    //       __malloc_heap_end = (char *)0xBFFF;
    //       uint8_t *a = malloc(1000);
    //       uint16_t *b = malloc(20000 * sizeof(uint16_t) / 2);
    //       if (!a || !b) errors |= 0x80;
    //       for (uint16_t i = 0; i < 1000; i++) a[i] = (uint8_t)i;
    //       for (uint16_t i = 0; i < 10000; i++) b[i] = i * 3;
    //       for (uint16_t i = 0; i < 1000; i++) if (a[i] != (uint8_t)i) errors++;
    //       for (uint16_t i = 0; i < 10000; i++) if (b[i] != (uint16_t)(i * 3)) errors++;
    //       free(a);
    //       uint8_t *c = malloc(500);                                // in the space a left
    //       GPIOR1 = (uint16_t)a >> 8;
    //       GPIOR2 = (uint16_t)b >> 8;
    //       if (c < a || c >= a + 1000) errors |= 0x40;
    //       if (malloc(30000) != 0) errors |= 0x20;
    //       GPIOR0 = errors == 0 ? 0xA5 : errors;
    //       for (;;) ;
    //   }
    private const string HeapInExternalMemory = """
        :100000000C9472000C9496000C9496000C9496003C
        :100010000C9496000C9496000C9496000C94960008
        :100020000C9496000C9496000C9496000C949600F8
        :100030000C9496000C9496000C9496000C949600E8
        :100040000C9496000C9496000C9496000C949600D8
        :100050000C9496000C9496000C9496000C949600C8
        :100060000C9496000C9496000C9496000C949600B8
        :100070000C9496000C9496000C9496000C949600A8
        :100080000C9496000C9496000C9496000C94960098
        :100090000C9496000C9496000C9496000C94960088
        :1000A0000C9496000C9496000C9496000C94960078
        :1000B0000C9496000C9496000C9496000C94960068
        :1000C0000C9496000C9496000C9496000C94960058
        :1000D0000C9496000C9496000C9496000C94960048
        :1000E0000C94960011241FBECFEFD1E2DEBFCDBF2E
        :1000F00000E00CBF8DEE8093740012E0A0E0B2E04F
        :10010000EEE8F4E000E00BBF02C007900D92A630CD
        :10011000B107D9F722E0A6E0B2E001C01D92AA30F3
        :10012000B207E1F70E9498000C9445020C9400007D
        :1001300090E080E0FC01F054292F282720830196CD
        :10014000811520E49207B1F790E080E0C0E0FC0167
        :10015000F0543081292F28273213CF5F0196811563
        :1001600020E49207A1F780E092E29093030280934B
        :1001700002028FEF9FEB909301028093000288EEC2
        :1001800093E00E941A018C0180E29EE40E941A0111
        :100190007C010115110511F0892B09F4C068F801E3
        :1001A00090E080E081930196883E23E09207D1F7AA
        :1001B000F70190E080E0819391930396803325E7E7
        :1001C0009207C9F7F80190E080E021912813CF5FF2
        :1001D0000196883E23E09207C1F7F70190E080E0A6
        :1001E000219131912817390709F0CF5F03968033A9
        :1001F00025E79207A9F7C8010E94B40184EF91E0B6
        :100200000E941A011ABDFBBC8017910728F0085103
        :100210001C4F8017910708F0C06480E395E70E94A7
        :100220001A01892B19F0C062CEBBFFCFC111FCCFE0
        :10023000C5EAFACF0F931F93CF93DF9382309105D6
        :1002400010F482E090E0E0910802F091090230E0C1
        :1002500020E0B0E0A0E0309799F42115310509F4D1
        :1002600047C0281B390B24303105C0F58A819B819A
        :100270006115710571F1FB0193838283FE0111C049
        :10028000408151810281138148175907F8F04817BE
        :10029000590799F4109761F012960C9312971396E0
        :1002A0001C933296CF01DF91CF911F910F9108954A
        :1002B0000093080210930902F4CF2115310519F0BB
        :1002C0004217530718F49A01BD01EF01DF01F8014D
        :1002D000C2CF9093090280930802D0CFFE01E20FB3
        :1002E000F31F819391932250310939832883DACF08
        :1002F0002091060230910702232B41F42091020243
        :1003000030910302309307022093060220910002ED
        :10031000309101022115310541F42DB73EB74091CE
        :10032000040250910502241B350B409106025091A6
        :1003300007024217530708F0B5CF241B350B2817C7
        :10034000390708F4AFCFBC016E5F7F4F2617370720
        :1003500008F4A8CF640F751F70930702609306021C
        :10036000FA01819391939ECFCF93DF930097E9F0A9
        :10037000FC01329713821282C0910802D0910902C7
        :10038000DE0130E020E02097A1F420813181820F4E
        :10039000931F20910602309107022817390709F0B0
        :1003A00067C0F0930702E0930602DF91CF910895B2
        :1003B000DA01AE17BF0708F040C012964D915C916C
        :1003C00013979D014115510599F7D9011396FC9397
        :1003D000EE9312974D915D91A40FB51FEA17FB079D
        :1003E00079F4808191810296840F951FD90111962D
        :1003F0009C938E938281938113969C938E931297F4
        :10040000B0E0A0E08A819B810097B9F5FE0181915F
        :100410009191E80FF91F80910602909107028E17C3
        :100420009F0719F6109761F51092090210920802C1
        :10043000D0930702C0930602B8CFB383A283408152
        :100440005181840F951FA817B90771F44E5F5F4F54
        :100450008D919C911197480F591F5183408312969B
        :100460008D919C91938382832115310509F0ADCF45
        :10047000F0930902E093080298CFDE01EC01C2CFAD
        :0E04800013961C921E921297D3CFF894FFCFC2
        :06048E0000000A0220003C
        :00000001FF
        """;

    private const int GPIOR0 = 0x3e;
    private const int GPIOR1 = 0x4a;
    private const int GPIOR2 = 0x4b;

    [Test(Description = "SRE set in .init3, a 16 KB block filled and checked, and malloc with the heap in external memory")]
    public void HeapAndBlockInExternalMemory()
    {
        var mega = new ArduinoMegaSimulation();
        var xmem = new ExternalMemoryPeripheral(mega.Cpu, ExternalMemoryPeripheral.Atmega2560Config);
        mega.WithHex(HeapInExternalMemory);

        mega.RunMilliseconds(200);

        Assert.Multiple(() =>
        {
            Assert.That(mega.Data[GPIOR0], Is.EqualTo(0xA5), "the firmware found no error");
            Assert.That(xmem.Enabled, Is.True);
            Assert.That(mega.Data[GPIOR1], Is.EqualTo(0x22), "the first block at the start of the heap, 0x2200");
            Assert.That(mega.Data[GPIOR2], Is.InRange(0x22, 0xbf), "the second block in the external heap");
            Assert.That(xmem.Memory[0xC000 + 0x1234], Is.EqualTo(0x26), "(uint8_t)(0x1234 ^ 0x12)");
            Assert.That(mega.Data.Length, Is.EqualTo(0x2200));
        });
    }

    [Test(Description = "The same firmware on the Mega without the interface stops on its first external access, as before")]
    public void WithoutTheInterfaceTheFirstExternalAccessThrows()
    {
        var mega = new ArduinoMegaSimulation();
        mega.WithHex(HeapInExternalMemory);
        Assert.That(() => mega.RunMilliseconds(200), Throws.Exception);
        Assert.That(mega.Data[GPIOR0], Is.Zero);
    }
}
