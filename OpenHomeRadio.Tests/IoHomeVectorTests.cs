using OpenHomeRadio.IoHome;

namespace OpenHomeRadio.Tests;

/// <summary>The worked examples from the published protocol documentation (public test vectors).</summary>
[TestClass]
public sealed class IoHomeVectorTests
{
    private const string CrcSampleHex = "F80000003F1A380B000161000080D8050002A624222E8BA351";
    private const ushort CrcSampleValue = 0x525F;
    private const string DocumentationKeyHex = "01020304050607080910111213141516";
    private const uint DocumentationNode = 0xABCDEF;
    private const string EncryptedKeyHex = "7E60491F976ADF653DB0ED785E49A201";
    private const ushort PairingSequence = 0x1234;
    private const byte PairingManufacturer = 0x02;
    private const byte PairingTag = 0x01;
    private const byte PairingControlByte0 = 0xFC; // key transfers use the length rule that excludes the MAC
    private const string PairingMacHex = "19E81EC43D5E";
    private const string PairingFrameHex = "FC0000003FABCDEF307E60491F976ADF653DB0ED785E49A2010201123419E81EC43D5E9BF2";

    private static readonly byte[] DocumentationKey = Convert.FromHexString(DocumentationKeyHex);

    [TestMethod]
    public void Crc16Kermit_MatchesDocumentedSample() =>
        Assert.AreEqual(CrcSampleValue, IoHomeCrypto.Crc16Kermit(Convert.FromHexString(CrcSampleHex)));

    [TestMethod]
    public void Crc16Kermit_OverFrameWithLowByteFirstCrc_IsZero()
    {
        // The frame carries the CRC low byte first: 5F 52.
        Assert.AreEqual((ushort)0, IoHomeCrypto.Crc16Kermit(Convert.FromHexString(CrcSampleHex + "5F52")));
        Assert.AreNotEqual((ushort)0, IoHomeCrypto.Crc16Kermit(Convert.FromHexString(CrcSampleHex + "525F")));
    }

    [TestMethod]
    public void ConstructIv1W_MatchesDocumentedVector() =>
        Assert.AreEqual("000143D2000000550500059955555555",
            Convert.ToHexString(IoHomeCrypto.ConstructIv1W(Convert.FromHexString("000143D2000000"), [0x05, 0x99])));

    [TestMethod]
    public void DocumentedIvPayload_IsAnExecuteStop() =>
        // command Execute, originator 0x01, ACEI 0x43, main parameter Stop, two functional parameters
        Assert.AreEqual("000143D2000000", Convert.ToHexString(
            [(byte)IoHomeCommand.Execute, 0x01, 0x43, (byte)((ushort)IoHomeAction.Stop >> 8), unchecked((byte)IoHomeAction.Stop), 0x00, 0x00]));

    [TestMethod]
    public void ConstructIv1WChecksum_MatchesTwoWayAskChallengeVector()
    {
        // iown-homecontrol linklayer.md worked example: AskChallenge (payload 0x31) with challenge 123456789ABC
        // yields MAC IV 31 55555555555555 0062 123456789ABC. Bytes 8-9 (0062) are the payload checksum, which is the
        // same two-accumulator checksum as 1W. This pins that our MAC arithmetic carries over to 2W; the 2W response
        // IV differs only in that the 6 challenge bytes replace the 2 sequence bytes plus 0x55 padding at offset 10.
        var iv = IoHomeCrypto.ConstructIv1W([0x31], [0x00, 0x00]);
        Assert.AreEqual("0062", Convert.ToHexString(iv.AsSpan(8, 2)));
        Assert.AreEqual("3155555555555555", Convert.ToHexString(iv.AsSpan(0, 8)));
    }

    [TestMethod]
    public void VeluxPairingKeyTransfer_RecoversAKeyThatAuthenticatesTheRemote()
    {
        // A real VELUX PAIR-button key transfer, captured 2026-11-25 from remote 0x2A606E. These frames carry NO MAC, so
        // the 16-byte encrypted key is 5A46527A2D2EC12ACB29893F491EFC4C (the parser mis-splits it as 12 data + 6 MAC).
        var encryptedKey = Convert.FromHexString("5A46527A2D2EC12ACB29893F491EFC4C");
        var recovered = IoHomeCrypto.Encrypt1WKey(encryptedKey, 0x2A606E);

        // The key is correct iff it authenticates that remote's ordinary Execute frames, captured separately.
        Assert.IsTrue(IoHomeFrame.TryParse(Convert.FromHexString("F60000003F2A606E000161C8000000064D51AC137FDC28C142"), out var execute));
        Assert.IsTrue(IoHomeKeys.Verify(recovered, execute), $"recovered key {Convert.ToHexString(recovered)} does not verify the Execute frame");
    }

    [TestMethod]
    public void VeluxPairingKeyTransfer_IsReproducedByteForByte() =>
        // The captured no-MAC key transfer (remote 0x2A606E, dest 0x0000BF, seq 0x06A5) must serialise byte-for-byte.
        Assert.AreEqual("FC000000BF2A606E305A46527A2D2EC12ACB29893F491EFC4C010106A5FC26", Convert.ToHexString(new IoHomeFrame
        {
            Command = IoHomeCommand.KeyTransfer1W,
            Destination = 0x0000BF,
            Source = 0x2A606E,
            Data = Convert.FromHexString("5A46527A2D2EC12ACB29893F491EFC4C"),
            Trailer = [0x01, 0x01],
            Sequence = 0x06A5,
        }.ToBytes()));

    [TestMethod]
    public void VeluxPairingKeyTransfer_ParsesWithNoMacAndFullKey()
    {
        Assert.IsTrue(IoHomeFrame.TryParse(Convert.FromHexString("FC000000BF2A606E305A46527A2D2EC12ACB29893F491EFC4C010106A5FC26"), out var frame));
        Assert.AreEqual(IoHomeCommand.KeyTransfer1W, frame.Command);
        Assert.AreEqual(0x0000BFu, frame.Destination);
        Assert.AreEqual(0x2A606Eu, frame.Source);
        Assert.AreEqual("5A46527A2D2EC12ACB29893F491EFC4C", Convert.ToHexString(frame.Data), "the full 16-byte key, not a MAC-truncated 12");
        Assert.AreEqual("0101", Convert.ToHexString(frame.Trailer));
        Assert.AreEqual((ushort)0x06A5, frame.Sequence);
        Assert.AreEqual(0, frame.Mac.Length, "a VELUX key transfer carries no MAC");
        Assert.AreEqual("FC000000BF2A606E305A46527A2D2EC12ACB29893F491EFC4C010106A5FC26", Convert.ToHexString(frame.ToBytes()), "round-trips");
    }

    [TestMethod]
    public void VeluxPairingRemove_IsReproducedByteForByte()
    {
        // Signing the RemoveController1W with the recovered key must reproduce the captured frame, confirming the key.
        var key = IoHomeCrypto.Encrypt1WKey(Convert.FromHexString("5A46527A2D2EC12ACB29893F491EFC4C"), 0x2A606E);
        Assert.AreEqual("F10000003F2A606E390006A46FA0571B67CD0727", Convert.ToHexString(new IoHomeFrame
        {
            Command = IoHomeCommand.RemoveController1W,
            Destination = IoHomeFrame.BroadcastAddress,
            Source = 0x2A606E,
            Data = [0x00],
            Sequence = 0x06A4,
        }.Sign(key).ToBytes()));
    }

    [TestMethod]
    public void Encrypt1WKey_MatchesDocumentedVector() =>
        Assert.AreEqual(EncryptedKeyHex, Convert.ToHexString(IoHomeCrypto.Encrypt1WKey(DocumentationKey, DocumentationNode)));

    [TestMethod]
    public void Encrypt1WKey_IsItsOwnInverse() =>
        Assert.AreEqual(DocumentationKeyHex, Convert.ToHexString(IoHomeCrypto.Encrypt1WKey(Convert.FromHexString(EncryptedKeyHex), DocumentationNode)));

    [TestMethod]
    public void Create1WMac_MatchesDocumentedVector() =>
        // The key-transfer MAC covers the command and the encrypted key, not the trailing manufacturer/tag bytes.
        Assert.AreEqual(PairingMacHex, Convert.ToHexString(IoHomeCrypto.Create1WMac(
            Convert.FromHexString("30" + EncryptedKeyHex), [(byte)(PairingSequence >> 8), unchecked((byte)PairingSequence)], DocumentationKey)));

    [TestMethod]
    public void PairingFrame_IsReproducedByteForByte()
    {
        var frame = new IoHomeFrame
        {
            Command = IoHomeCommand.KeyTransfer1W,
            Destination = IoHomeFrame.BroadcastAddress,
            Source = DocumentationNode,
            Sequence = PairingSequence,
            Data = IoHomeCrypto.Encrypt1WKey(DocumentationKey, DocumentationNode),
            Trailer = [PairingManufacturer, PairingTag],
        }.Sign(DocumentationKey);

        Assert.IsNull(frame.ControlByte0, "control byte 0 is computed, not forced");
        Assert.AreEqual(PairingMacHex, Convert.ToHexString(frame.Mac));
        var bytes = frame.ToBytes();
        Assert.AreEqual(PairingControlByte0, bytes[0]);
        Assert.AreEqual(PairingFrameHex, Convert.ToHexString(bytes));
    }

    [TestMethod]
    public void PairingFrame_ParsesAndYieldsTheDocumentedKey()
    {
        Assert.IsTrue(IoHomeFrame.TryParse(Convert.FromHexString(PairingFrameHex), out var frame));
        Assert.AreEqual(IoHomeCommand.KeyTransfer1W, frame.Command);
        Assert.AreEqual(IoHomeFrame.BroadcastAddress, frame.Destination);
        Assert.AreEqual(DocumentationNode, frame.Source);
        Assert.AreEqual(PairingSequence, frame.Sequence);
        Assert.AreEqual(EncryptedKeyHex, Convert.ToHexString(frame.Data));
        Assert.AreEqual("0201", Convert.ToHexString(frame.Trailer));
        Assert.AreEqual(PairingMacHex, Convert.ToHexString(frame.Mac));
        Assert.AreEqual(PairingFrameHex, Convert.ToHexString(frame.ToBytes()), "re-serialising a parsed frame reproduces it");

        Assert.AreEqual(DocumentationKeyHex, Convert.ToHexString(IoHomeKeys.RecoverFromKeyTransfer(frame)));
        Assert.IsTrue(IoHomeKeys.Verify(DocumentationKey, frame));
    }
}
