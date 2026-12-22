// Copyright (c) Tide Foundation Limited.
// Licensed under the Apache License, Version 2.0. See LICENSE-APACHE-2.0 in the project root.

using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.X509;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Tide.Asgard.AspNetCore.Authentication.mTLS;

/// <summary>
/// A realm's X.509 certificate revocation list (RFC 5280), as Tidecloak publishes it at
/// <c>/realms/{realm}/tide-server-identity/crl.der</c>. The list is signed with Ed25519 by the realm root CA, and names
/// the serial numbers that CA has revoked.
/// </summary>
internal sealed class RealmRevocationList
{
	/// <summary>The Ed25519 algorithm identifier (RFC 8410), the only signature algorithm a realm CRL is signed with.</summary>
	private const string Ed25519Oid = "1.3.101.112";

	private readonly HashSet<string> revokedSerials;

	private RealmRevocationList(DateTimeOffset thisUpdate, DateTimeOffset nextUpdate, HashSet<string> revokedSerials)
	{
		ThisUpdate = thisUpdate;
		NextUpdate = nextUpdate;
		this.revokedSerials = revokedSerials;
	}

	public DateTimeOffset ThisUpdate { get; }

	/// <summary>After this instant the list says nothing reliable about revocation.</summary>
	public DateTimeOffset NextUpdate { get; }

	/// <summary>
	/// Parses a DER-encoded CRL and checks its signature against the realm root CA. Fails if the bytes are not a CRL
	/// with Ed25519 signature and a nextUpdate, or if the signature does not verify under <paramref name="realmRootCa"/>.
	/// </summary>
	public static RealmRevocationList Parse(byte[] der, X509Certificate2 realmRootCa)
	{
		ArgumentNullException.ThrowIfNull(der);
		ArgumentNullException.ThrowIfNull(realmRootCa);

		var outer = new AsnReader(der, AsnEncodingRules.DER);
		var certificateList = outer.ReadSequence();
		outer.ThrowIfNotEmpty();

		// the signature covers the exact encoding of the TBSCertList, so it is kept as it arrived
		var tbsEncoded = certificateList.ReadEncodedValue();

		var signatureAlgorithm = certificateList.ReadSequence();
		if (signatureAlgorithm.ReadObjectIdentifier() != Ed25519Oid)
			throw new InvalidDataException("The revocation list is not signed with Ed25519.");
		var signature = certificateList.ReadBitString(out int unusedSignatureBits);
		if (unusedSignatureBits != 0)
			throw new InvalidDataException("The revocation list signature is not a whole number of bytes.");
		certificateList.ThrowIfNotEmpty();

		if (!VerifySignature(tbsEncoded.ToArray(), signature, realmRootCa))
			throw new InvalidDataException("The revocation list signature does not verify under the realm root CA.");

		var tbs = new AsnReader(tbsEncoded, AsnEncodingRules.DER).ReadSequence();

		// version is optional; a CRL without one is v1
		if (tbs.HasData && tbs.PeekTag().Equals(Asn1Tag.Integer))
			_ = tbs.ReadEncodedValue();

		var innerSignatureAlgorithm = tbs.ReadSequence();
		if (innerSignatureAlgorithm.ReadObjectIdentifier() != Ed25519Oid)
			throw new InvalidDataException("The revocation list's signature algorithm does not match its signed contents.");

		_ = tbs.ReadEncodedValue(); // issuer

		var thisUpdate = ReadTime(tbs);
		if (!tbs.HasData || !IsTime(tbs.PeekTag()))
			throw new InvalidDataException("The revocation list has no nextUpdate, so its validity cannot be checked.");
		var nextUpdate = ReadTime(tbs);

		var revokedSerials = new HashSet<string>(StringComparer.Ordinal);
		// revokedCertificates is a SEQUENCE OF; the crlExtensions after it are context-tagged and are not needed here
		if (tbs.HasData && tbs.PeekTag().Equals(Asn1Tag.Sequence))
		{
			var revoked = tbs.ReadSequence();
			while (revoked.HasData)
			{
				var entry = revoked.ReadSequence();
				revokedSerials.Add(SerialKey(entry.ReadIntegerBytes().Span));
				_ = entry.ReadEncodedValue(); // revocationDate; crlEntryExtensions are not needed here
			}
		}

		return new RealmRevocationList(thisUpdate, nextUpdate, revokedSerials);
	}

	/// <summary>Whether the certificate's serial number is on this list. The certificate must belong to the same CA.</summary>
	public bool IsRevoked(X509Certificate2 certificate) => revokedSerials.Contains(SerialKeyOf(certificate));

	/// <summary>
	/// The serial number as upper-case hex, with leading zero bytes dropped, so a CRL entry and a certificate compare equal
	/// whatever padding their encodings carry.
	/// </summary>
	internal static string SerialKey(ReadOnlySpan<byte> bigEndian)
	{
		int start = 0;
		while (start < bigEndian.Length && bigEndian[start] == 0) start++;
		return start == bigEndian.Length ? "0" : Convert.ToHexString(bigEndian[start..]);
	}

	/// <summary>
	/// The certificate's serial number in the form <see cref="SerialKey"/> uses. .NET returns the serial little-endian,
	/// which is reversed here so it matches the big-endian DER INTEGER a CRL carries.
	/// </summary>
	internal static string SerialKeyOf(X509Certificate2 certificate)
	{
		var littleEndian = certificate.GetSerialNumber();
		Array.Reverse(littleEndian);
		return SerialKey(littleEndian);
	}

	private static bool VerifySignature(byte[] message, byte[] signature, X509Certificate2 realmRootCa)
	{
		var parsed = new X509CertificateParser().ReadCertificate(realmRootCa.RawData);
		if (parsed.GetPublicKey() is not Ed25519PublicKeyParameters publicKey)
			return false;

		var verifier = new Ed25519Signer();
		verifier.Init(false, publicKey);
		verifier.BlockUpdate(message, 0, message.Length);
		return verifier.VerifySignature(signature);
	}

	private static bool IsTime(Asn1Tag tag) => tag.Equals(Asn1Tag.UtcTime) || tag.Equals(Asn1Tag.GeneralizedTime);

	private static DateTimeOffset ReadTime(AsnReader reader)
	{
		var tag = reader.PeekTag();
		if (tag.Equals(Asn1Tag.UtcTime)) return reader.ReadUtcTime();
		if (tag.Equals(Asn1Tag.GeneralizedTime)) return reader.ReadGeneralizedTime();
		throw new InvalidDataException("Expected a UTCTime or GeneralizedTime in the revocation list.");
	}
}
