using Cryptide.Key;
using Microsoft.IdentityModel.Tokens;
using Ork.Clients.Providers;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Tide.Asgard.Tests.Support;

/// <summary>
/// A realm made up for a test: its Ed25519 signing key, and the root CA certificate that carries it. It writes to a
/// folder what a resource has there once it is enrolled, without a Tidecloak having signed anything.
/// </summary>
internal sealed class TestRealm
{
	private readonly AsymmetricCipherKeyPair signingKey;
	private readonly byte[] rootCa;

	/// <summary>The realm's public key, as a Tidecloak adaptor's jwk carries it.</summary>
	public string PublicKey => Base64UrlEncoder.Encode(((Ed25519PublicKeyParameters)signingKey.Public).GetEncoded());

	public TestRealm()
	{
		var generator = new Ed25519KeyPairGenerator();
		generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
		signingKey = generator.GenerateKeyPair();

		var name = new X509Name($"CN=realm_{AsgardTestHost.REALM}_ca");
		var certificate = new X509V3CertificateGenerator();
		certificate.SetSerialNumber(BigInteger.One);
		certificate.SetIssuerDN(name);
		certificate.SetSubjectDN(name);
		certificate.SetNotBefore(DateTime.UtcNow.AddDays(-1));
		certificate.SetNotAfter(DateTime.UtcNow.AddDays(1));
		certificate.SetPublicKey(signingKey.Public);
		rootCa = certificate.Generate(new Asn1SignatureFactory("Ed25519", signingKey.Private)).GetEncoded();
	}

	/// <summary>
	/// Leaves an enrolled identity in <paramref name="folder"/>: the resource's keys, a certificate for its identity
	/// key, and the realm's root CA. Enrollment checks that the certificate is for the key and that the root carries
	/// the realm's key - not who signed the certificate, which is the TLS handshake's to check.
	/// </summary>
	public void WriteEnrolledIdentity(string folder)
	{
		var identityKey = TideKey.NewKey(TideComponentSchemeType.P256);
		new FileResourceKeyProvider(Path.Combine(folder, "resource.key"), Path.Combine(folder, "tide.key"))
			.SetResourceKey(identityKey, TideKey.NewKey(TideComponentSchemeType.Ed25519));

		using var ecdsa = ECDsa.Create();
		ecdsa.ImportPkcs8PrivateKey(identityKey.GetPrivate().GetRawData(), out _);
		using var certificate = new CertificateRequest($"CN=client_{AsgardTestHost.CLIENT_ID}", ecdsa, HashAlgorithmName.SHA256)
			.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

		File.WriteAllBytes(Path.Combine(folder, "resource.crt"), certificate.Export(X509ContentType.Cert));
		File.WriteAllBytes(Path.Combine(folder, "root.crt"), rootCa);
	}
}
