// X25519 (RFC 7748) key agreement, written for clarity over speed with BigInteger.
// One scalar multiplication takes a few milliseconds, which is plenty for locking and
// unlocking a handoff file. Not constant time: the keys here protect a file at rest,
// there is no network peer to time it.

using System;
using System.Numerics;

namespace Synthos.AvatarReceiver.Crypto
{
    public static class X25519
    {
        public const int KeySize = 32;

        private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
        private static readonly BigInteger A24 = 121665;

        private static readonly byte[] BasePoint = MakeBasePoint();

        private static byte[] MakeBasePoint()
        {
            var b = new byte[KeySize];
            b[0] = 9;
            return b;
        }

        /// <summary>The public key for a 32-byte private key (it is clamped here).</summary>
        public static byte[] PublicKey(byte[] privateKey) => ScalarMult(privateKey, BasePoint);

        /// <summary>The shared secret of a private key and the other side's public key.</summary>
        public static byte[] SharedSecret(byte[] privateKey, byte[] otherPublicKey)
        {
            var shared = ScalarMult(privateKey, otherPublicKey);
            // An all-zero result means the other key was a low-order point: refuse it
            int acc = 0;
            foreach (var b in shared) acc |= b;
            if (acc == 0) throw new InvalidOperationException("Invalid public key.");
            return shared;
        }

        public static byte[] ScalarMult(byte[] scalar, byte[] uCoordinate)
        {
            if (scalar == null || scalar.Length != KeySize) throw new ArgumentException("Scalar must be 32 bytes.");
            if (uCoordinate == null || uCoordinate.Length != KeySize) throw new ArgumentException("Point must be 32 bytes.");

            var k = (byte[])scalar.Clone();
            k[0] &= 248;
            k[31] &= 127;
            k[31] |= 64;

            var u = (byte[])uCoordinate.Clone();
            u[31] &= 127;

            BigInteger kn = Decode(k);
            BigInteger x1 = Mod(Decode(u));
            BigInteger x2 = BigInteger.One, z2 = BigInteger.Zero;
            BigInteger x3 = x1, z3 = BigInteger.One;
            int swap = 0;

            for (int t = 254; t >= 0; t--)
            {
                int kt = (int)((kn >> t) & BigInteger.One);
                swap ^= kt;
                if (swap == 1)
                {
                    (x2, x3) = (x3, x2);
                    (z2, z3) = (z3, z2);
                }
                swap = kt;

                BigInteger a = Mod(x2 + z2);
                BigInteger aa = Mod(a * a);
                BigInteger b = Mod(x2 - z2);
                BigInteger bb = Mod(b * b);
                BigInteger e = Mod(aa - bb);
                BigInteger c = Mod(x3 + z3);
                BigInteger d = Mod(x3 - z3);
                BigInteger da = Mod(d * a);
                BigInteger cb = Mod(c * b);

                BigInteger sum = Mod(da + cb);
                BigInteger diff = Mod(da - cb);
                x3 = Mod(sum * sum);
                z3 = Mod(x1 * Mod(diff * diff));
                x2 = Mod(aa * bb);
                z2 = Mod(e * Mod(aa + A24 * e));
            }

            if (swap == 1)
            {
                (x2, x3) = (x3, x2);
                (z2, z3) = (z3, z2);
            }

            BigInteger result = Mod(x2 * BigInteger.ModPow(z2, P - 2, P));
            return Encode(result);
        }

        private static BigInteger Mod(BigInteger a)
        {
            BigInteger r = a % P;
            return r.Sign < 0 ? r + P : r;
        }

        // Little-endian, with a trailing zero byte so the value is never read as negative
        private static BigInteger Decode(byte[] bytes)
        {
            var tmp = new byte[KeySize + 1];
            Array.Copy(bytes, tmp, KeySize);
            return new BigInteger(tmp);
        }

        private static byte[] Encode(BigInteger value)
        {
            var raw = value.ToByteArray();
            var result = new byte[KeySize];
            Array.Copy(raw, result, Math.Min(KeySize, raw.Length));
            return result;
        }
    }
}
