// Locking for handoff files.
//
// The client's key pair comes from their password: PBKDF2-HMAC-SHA256 over the password and a
// random salt gives the X25519 private key, so nothing secret is ever stored and the same
// password opens the file on any computer. Only the public key and the salt go in the request.
//
// A locked file is: magic, the password salt and iteration count (so the client only needs their
// password), the maker's one-time public key, an IV, the AES-256-CBC ciphertext, and an
// HMAC-SHA256 over everything before it (encrypt-then-MAC). The AES and HMAC keys come
// from the X25519 shared secret through HKDF-SHA256. The HMAC is checked over the whole file
// before anything is decrypted, so a wrong password or a damaged file never yields output.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Synthos.AvatarReceiver.Crypto
{
    public class HandoffUnlockException : Exception
    {
        public HandoffUnlockException(string message) : base(message) { }
    }

    public static class HandoffCrypto
    {
        public const int DefaultIterations = 310000;
        public const int SaltSize = 16;

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SYNHO\x01\0\0");
        private const int MacSize = 32;
        private const int IvSize = 16;
        private static readonly byte[] HkdfInfo = Encoding.ASCII.GetBytes("Synthos avatar handoff v1");

        public static byte[] RandomBytes(int count)
        {
            var b = new byte[count];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        /// <summary>The private key a password and salt make. Same inputs, same key, on any computer.</summary>
        public static byte[] DerivePrivateKey(string password, byte[] salt, int iterations)
        {
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Password is empty.");
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(X25519.KeySize);
        }

        public static byte[] DerivePublicKey(string password, byte[] salt, int iterations)
            => X25519.PublicKey(DerivePrivateKey(password, salt, iterations));

        /// <summary>Locks <paramref name="plainPath"/> for the holder of <paramref name="recipientPublicKey"/>.</summary>
        public static void Lock(string plainPath, string lockedPath, byte[] recipientPublicKey, byte[] salt, int iterations)
        {
            if (salt == null || salt.Length != SaltSize) throw new ArgumentException("Salt must be 16 bytes.");
            byte[] ephemeral = RandomBytes(X25519.KeySize);
            byte[] ephemeralPublic = X25519.PublicKey(ephemeral);
            byte[] shared = X25519.SharedSecret(ephemeral, recipientPublicKey);
            DeriveKeys(shared, ephemeralPublic, recipientPublicKey, out var encKey, out var macKey);
            byte[] iv = RandomBytes(IvSize);

            using (var output = new FileStream(lockedPath, FileMode.Create, FileAccess.Write))
            using (var hmac = new HMACSHA256(macKey))
            {
                var tee = new HashingWriteStream(output, hmac);
                tee.Write(Magic, 0, Magic.Length);
                tee.Write(salt, 0, salt.Length);
                var iter = BitConverter.GetBytes(iterations);
                if (!BitConverter.IsLittleEndian) Array.Reverse(iter);
                tee.Write(iter, 0, iter.Length);
                tee.Write(ephemeralPublic, 0, ephemeralPublic.Length);
                tee.Write(iv, 0, iv.Length);

                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;
                    using (var input = File.OpenRead(plainPath))
                    using (var crypto = new CryptoStream(tee, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        input.CopyTo(crypto, 1 << 20);
                        crypto.FlushFinalBlock();
                    }
                }

                hmac.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                output.Write(hmac.Hash, 0, MacSize);
            }
        }

        /// <summary>Unlocks a file made by <see cref="Lock"/> with the client's password.</summary>
        public static void Unlock(string lockedPath, string plainPath, string password)
        {
            using (var input = File.OpenRead(lockedPath))
            {
                long headerSize = Magic.Length + SaltSize + 4 + X25519.KeySize + IvSize;
                if (input.Length < headerSize + 16 + MacSize)
                    throw new HandoffUnlockException("This doesn't look like a handoff file. It's too small.");

                var magic = ReadExact(input, Magic.Length);
                for (int i = 0; i < Magic.Length; i++)
                    if (magic[i] != Magic[i])
                        throw new HandoffUnlockException("This isn't a handoff file, or it was made with a newer version. Try updating the Synthos packages.");

                byte[] salt = ReadExact(input, SaltSize);
                var iterBytes = ReadExact(input, 4);
                if (!BitConverter.IsLittleEndian) Array.Reverse(iterBytes);
                int iterations = BitConverter.ToInt32(iterBytes, 0);
                if (iterations < 1000 || iterations > 10000000)
                    throw new HandoffUnlockException("The handoff file is damaged.");
                byte[] ephemeralPublic = ReadExact(input, X25519.KeySize);
                byte[] iv = ReadExact(input, IvSize);

                byte[] privateKey = DerivePrivateKey(password, salt, iterations);
                byte[] recipientPublic = X25519.PublicKey(privateKey);
                byte[] shared;
                try { shared = X25519.SharedSecret(privateKey, ephemeralPublic); }
                catch (InvalidOperationException) { throw new HandoffUnlockException("The handoff file is damaged."); }
                DeriveKeys(shared, ephemeralPublic, recipientPublic, out var encKey, out var macKey);

                long macStart = input.Length - MacSize;

                // Pass 1: check the MAC over everything before it
                using (var hmac = new HMACSHA256(macKey))
                {
                    input.Position = 0;
                    var buffer = new byte[1 << 20];
                    long remaining = macStart;
                    while (remaining > 0)
                    {
                        int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (n <= 0) throw new HandoffUnlockException("The handoff file is cut short.");
                        hmac.TransformBlock(buffer, 0, n, null, 0);
                        remaining -= n;
                    }
                    hmac.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    byte[] expected = ReadExact(input, MacSize);
                    if (!FixedTimeEquals(hmac.Hash, expected))
                        throw new HandoffUnlockException(
                            "Wrong password. If you're sure it's right, the file might be for a different request or got damaged.");
                }

                // Pass 2: decrypt
                input.Position = headerSize;
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;
                    using (var output = new FileStream(plainPath, FileMode.Create, FileAccess.Write))
                    using (var crypto = new CryptoStream(output, aes.CreateDecryptor(), CryptoStreamMode.Write))
                    {
                        var buffer = new byte[1 << 20];
                        long remaining = macStart - headerSize;
                        while (remaining > 0)
                        {
                            int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                            if (n <= 0) throw new HandoffUnlockException("The handoff file is cut short.");
                            crypto.Write(buffer, 0, n);
                            remaining -= n;
                        }
                        crypto.FlushFinalBlock();
                    }
                }
            }
        }

        private static void DeriveKeys(byte[] shared, byte[] ephemeralPublic, byte[] recipientPublic,
            out byte[] encKey, out byte[] macKey)
        {
            var salt = new byte[ephemeralPublic.Length + recipientPublic.Length];
            Buffer.BlockCopy(ephemeralPublic, 0, salt, 0, ephemeralPublic.Length);
            Buffer.BlockCopy(recipientPublic, 0, salt, ephemeralPublic.Length, recipientPublic.Length);
            byte[] okm = Hkdf(shared, salt, HkdfInfo, 64);
            encKey = new byte[32];
            macKey = new byte[32];
            Buffer.BlockCopy(okm, 0, encKey, 0, 32);
            Buffer.BlockCopy(okm, 32, macKey, 0, 32);
        }

        /// <summary>HKDF-SHA256 (RFC 5869).</summary>
        public static byte[] Hkdf(byte[] ikm, byte[] salt, byte[] info, int length)
        {
            byte[] prk;
            using (var extract = new HMACSHA256(salt ?? new byte[32])) prk = extract.ComputeHash(ikm);

            var okm = new byte[length];
            var previous = Array.Empty<byte>();
            int offset = 0;
            using (var expand = new HMACSHA256(prk))
            {
                for (byte counter = 1; offset < length; counter++)
                {
                    var input = new byte[previous.Length + info.Length + 1];
                    Buffer.BlockCopy(previous, 0, input, 0, previous.Length);
                    Buffer.BlockCopy(info, 0, input, previous.Length, info.Length);
                    input[input.Length - 1] = counter;
                    previous = expand.ComputeHash(input);
                    int n = Math.Min(previous.Length, length - offset);
                    Buffer.BlockCopy(previous, 0, okm, offset, n);
                    offset += n;
                }
            }
            return okm;
        }

        public static string Sha256File(string path)
        {
            using (var sha = SHA256.Create())
            using (var s = File.OpenRead(path))
                return ToHex(sha.ComputeHash(s));
        }

        public static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static byte[] FromHex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            var b = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = s.Read(b, read, count - read);
                if (n <= 0) throw new HandoffUnlockException("The handoff file is cut short.");
                read += n;
            }
            return b;
        }

        /// <summary>Writes through to a stream and feeds the same bytes to an HMAC.</summary>
        private sealed class HashingWriteStream : Stream
        {
            private readonly Stream _inner;
            private readonly HMAC _hmac;

            public HashingWriteStream(Stream inner, HMAC hmac)
            {
                _inner = inner;
                _hmac = hmac;
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _hmac.TransformBlock(buffer, offset, count, null, 0);
                _inner.Write(buffer, offset, count);
            }

            // CryptoStream closes the stream it writes to; the file stream is closed by its own using
            protected override void Dispose(bool disposing) { }

            public override void Flush() => _inner.Flush();
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
