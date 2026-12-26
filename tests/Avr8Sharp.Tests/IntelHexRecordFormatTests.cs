using AVR8Sharp.Core.Utils;

namespace Avr8Sharp.Tests;

/// <summary>
/// The Intel HEX record format as IntelHex.Parse reads it: ':' count(1) address(2) type(1) data(count) checksum(1), the sum of
/// every byte of a record 0 modulo 256; types 00 data, 01 end of file, 02 extended segment address (base = value * 16),
/// 04 extended linear address (base = value * 65536), 03 and 05 start addresses, which a loader of a flash image ignores.
/// </summary>
[TestFixture]
public class IntelHexRecordFormatTests
{
	private static string Rec (int type, int address, params byte[] data)
	{
		var bytes = new List<byte> { (byte)data.Length, (byte)(address >> 8), (byte)address, (byte)type };
		bytes.AddRange (data);
		bytes.Add ((byte)-bytes.Sum (b => b));
		return ":" + string.Concat (bytes.Select (b => b.ToString ("X2")));
	}

	[Test (Description = "Record format: a record whose length field disagrees with its size, a non-hex digit, a missing ':' and a type " +
	                       "the format does not define are each reported; the good records around them still load")]
	public void MalformedRecordsAreReportedOneEach ()
	{
		var target = new byte[16];
		var hex = string.Join ("\n", Rec (0, 0, 0x11), ":02000000AA54", ":0100010G22CC", "0100020033CA", Rec (6, 0, 1), Rec (0, 3, 0x44), Rec (1, 0));
		var info = IntelHex.Parse (hex, target);
		Assert.Multiple (() => {
			Assert.That (info.Errors, Has.Count.EqualTo (4), string.Join ("; ", info.Errors));
			Assert.That (info.Errors[3], Does.Contain ("unknown record type 0x06"));
			Assert.That (target[0], Is.EqualTo (0x11));
			Assert.That (target[3], Is.EqualTo (0x44));
			Assert.That (info.MaxAddress, Is.EqualTo (3));
			Assert.That (info.ByteCount, Is.EqualTo (2));
		});
	}

	[Test (Description = "Types 02 and 04 carry exactly two data bytes; one with another count is an error and leaves the base as it was")]
	public void ExtendedAddressRecordsNeedTwoBytes ()
	{
		var target = new byte[16];
		var info = IntelHex.Parse (string.Join ("\n", Rec (2, 0, 0x10), Rec (4, 0, 0, 1, 2), Rec (0, 5, 0x55), Rec (1, 0)), target);
		Assert.Multiple (() => {
			Assert.That (info.Errors, Has.Count.EqualTo (2));
			Assert.That (target[5], Is.EqualTo (0x55));
		});
	}

	[Test (Description = "Checksum: the two's complement of the sum of the other bytes, in upper or lower case digits. strict: false still " +
	                       "applies a record whose checksum fails (and reports it)")]
	public void ChecksumAndLenientMode ()
	{
		var target = new byte[4];
		var good = Rec (0, 0, 0xAB).ToLowerInvariant ();
		var bad = Rec (0, 1, 0xCD)[..^2] + "00";
		var info = IntelHex.Parse (string.Join ("\n", good, bad, Rec (1, 0)), target, strict: false);
		Assert.Multiple (() => {
			Assert.That (info.Errors, Has.Count.EqualTo (1).And.Some.Contain ("checksum"));
			Assert.That (target[0], Is.EqualTo (0xAB));
			Assert.That (target[1], Is.EqualTo (0xCD));
		});
	}

	[Test (Description = "Bytes past the end of the target are dropped and reported once; MaxAddress still names the highest byte the image writes")]
	public void BytesPastTheTargetAreReportedOnce ()
	{
		var target = new byte[2];
		var info = IntelHex.Parse (string.Join ("\n", Rec (0, 1, 1, 2, 3), Rec (0, 8, 4), Rec (1, 0)), target);
		Assert.Multiple (() => {
			Assert.That (info.Errors, Has.Count.EqualTo (1));
			Assert.That (info.MaxAddress, Is.EqualTo (8));
			Assert.That (target, Is.EqualTo (new byte[] { 0, 1 }));
		});
	}

	[Test (Description = "An .eep image starts erased: the bytes the file does not name read 0xFF; an empty image reports MaxAddress 0")]
	public void EepromImageStartsErased ()
	{
		var image = IntelHex.ParseEeprom (string.Join ("\n", Rec (0, 2, 0x12), Rec (1, 0)), 4, out var info);
		var empty = IntelHex.Parse ("", new byte[1]);
		Assert.Multiple (() => {
			Assert.That (image, Is.EqualTo (new byte[] { 0xFF, 0xFF, 0x12, 0xFF }));
			Assert.That (info.Errors, Is.Empty);
			Assert.That (empty.MaxAddress, Is.EqualTo (0));
			Assert.That (empty.ByteCount, Is.EqualTo (0));
		});
	}
}
