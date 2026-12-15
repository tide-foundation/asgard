import * as crypto from 'node:crypto';

/**
 * The name TideCloak serves a realm's mTLS endpoint under, on port 8443: `{DomainSafeRealmName}.client.{host}`.
 *
 * This mirrors `Cryptide.Tools.RealmHostName` in ork (Cryptide/Cryptide/Tools/RealmHostName.cs) - `domainSafeRealmName`
 * its `DomainSafeRealmName`, `realmMtlsHost` its `Build` - the one implementation Asgard and the ORKs share; its vectors
 * are tested there, in ork's Ork.Tests/Cryptide. The suite cannot call C#, so it carries this copy, and the end-to-end
 * suites check it against the real TideCloak. Change it only together with Cryptide.
 */

const BASE32_ALPHABET = 'abcdefghijklmnopqrstuvwxyz234567';

/** Lowercase RFC 4648 base32 without the '=' padding, which a host name cannot carry. */
function base32(data: Buffer): string {
  let encoded = '';
  let buffer = 0;
  let bufferedBits = 0;
  for (const value of data) {
    buffer = (buffer << 8) | value;
    bufferedBits += 8;
    while (bufferedBits >= 5) {
      bufferedBits -= 5;
      encoded += BASE32_ALPHABET[(buffer >> bufferedBits) & 31];
    }
    buffer &= (1 << bufferedBits) - 1; // keep only the bits not written yet
  }
  // the last character takes the remaining bits, filled up with zero bits
  if (bufferedBits > 0) encoded += BASE32_ALPHABET[(buffer << (5 - bufferedBits)) & 31];
  return encoded;
}

/**
 * The realm's DomainSafeRealmName: SHA-256 over the UTF-8 bytes of the realm name exactly as configured - case kept,
 * nothing trimmed or normalised - in lowercase base32 without padding. Always 52 characters of a-z and 2-7.
 */
export const domainSafeRealmName = (realm: string): string =>
  base32(crypto.createHash('sha256').update(realm, 'utf8').digest());

/**
 * The realm's mTLS host on the TideCloak at `tidecloakUrl`: the realm's DomainSafeRealmName, `.client.`, then
 * TideCloak's host in lowercase, without a port. Like Cryptide, it refuses a host that is an IP address, empty, or ends with a dot.
 */
export function realmMtlsHost(realm: string, tidecloakUrl: string | URL): string {
  const host = new URL(tidecloakUrl).hostname.toLowerCase();
  // URL parsing writes every IPv4 form as dotted decimal, and keeps the brackets on IPv6
  if (host === '' || host.endsWith('.') || host.startsWith('[') || /^\d+\.\d+\.\d+\.\d+$/.test(host)) {
    throw new Error(`'${host}' is not a TideCloak host a realm mTLS host name can be built on`);
  }
  return `${domainSafeRealmName(realm)}.client.${host}`;
}
