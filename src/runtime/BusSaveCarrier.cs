using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CIM2.Bus
{
    // The final game Deflate member may read ahead to EOF. Inspect the underlying
    // local file or cloud part directly; restore the caller's read cursor.
    public static class SaveCarrier
    {
        public const int MaximumPayloadBytes = 64 * 1024 * 1024;
        const int DigestSize = 32;
        const int LengthSize = 8;
        const int FooterSize = 56;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("CIM2BUSSAVE00001");

        // false/null error means an ordinary save with no extension.
        public static bool TryRead(Stream baseStream, out byte[] payload, out string error)
        {
            payload = null;
            error = null;
            if (baseStream == null)
            {
                error = "Missing save stream.";
                return false;
            }
            lock (baseStream)
            {
                try
                {
                    if (!baseStream.CanRead || !baseStream.CanSeek)
                    {
                        error = "Reading a save footer requires a readable, seekable stream.";
                        return false;
                    }
                    long position = baseStream.Position;
                    try
                    {
                        payload = ReadPayload(baseStream);
                        return payload != null;
                    }
                    finally { baseStream.Position = position; }
                }
                catch (IOException ex) { error = ex.Message; }
                catch (NotSupportedException ex) { error = ex.Message; }
                catch (ObjectDisposedException ex) { error = ex.Message; }
                catch (UnauthorizedAccessException ex) { error = ex.Message; }
                payload = null;
                return false;
            }
        }

        // A nonempty stream must also be readable so retries replace a previous
        // footer and cannot silently append to a recognized damaged extension.
        public static void Write(Stream baseStream, byte[] payload)
        {
            if (baseStream == null) throw new ArgumentNullException("baseStream");
            if (payload == null) throw new ArgumentNullException("payload");
            if (payload.Length > MaximumPayloadBytes) throw new ArgumentOutOfRangeException("payload");
            lock (baseStream)
            {
                if (!baseStream.CanWrite || !baseStream.CanSeek)
                    throw new NotSupportedException("Writing a save footer requires a writable, seekable stream.");
                long originalLength = baseStream.Length;
                if (originalLength != 0 && !baseStream.CanRead)
                    throw new NotSupportedException("Replacing a save footer requires read access.");
                long originalPosition = baseStream.Position;
                byte[] oldPayload = null;
                string error = null;
                if (originalLength != 0 && !TryRead(baseStream, out oldPayload, out error) && error != null)
                    throw new IOException(error);
                long start = oldPayload == null ? originalLength : originalLength - FooterSize - oldPayload.Length;
                byte[] footer = MakeFooter(payload);
                byte[] oldFooter = oldPayload == null ? null : MakeFooter(oldPayload);
                // Allocation and hashing finish before any of the existing bytes change.
                baseStream.Position = start;
                try
                {
                    WriteRecord(baseStream, payload, footer);
                }
                catch
                {
                    // Production writes into the game's temporary save. A failure
                    // restoring this stream must also reach the caller to abort it.
                    baseStream.Position = start;
                    if (oldPayload == null) baseStream.SetLength(originalLength);
                    else WriteRecord(baseStream, oldPayload, oldFooter);
                    baseStream.Position = originalPosition;
                    throw;
                }
            }
        }

        static void WriteRecord(Stream stream, byte[] data, byte[] footer)
        {
            stream.Write(data, 0, data.Length);
            stream.Write(footer, 0, footer.Length);
            if (stream.Length != stream.Position) stream.SetLength(stream.Position);
        }

        static byte[] MakeFooter(byte[] data)
        {
            byte[] result = new byte[FooterSize];
            byte[] length = BitConverter.GetBytes((long)data.Length);
            if (!BitConverter.IsLittleEndian) Array.Reverse(length);
            Array.Copy(length, result, length.Length);
            using (SHA256 sha = SHA256.Create())
                Array.Copy(sha.ComputeHash(data), 0, result, LengthSize, DigestSize);
            Array.Copy(Magic, 0, result, LengthSize + DigestSize, Magic.Length);
            return result;
        }

        static byte[] ReadPayload(Stream stream)
        {
            long length = stream.Length;
            int count = (int)Math.Min(length, FooterSize);
            if (count == 0) return null;
            stream.Position = length - count;
            byte[] tail = new byte[count];
            ReadFully(stream, tail);
            if (!EndsWithMagic(tail, Magic.Length))
            {
                // When a write lost the end of its magic, only identify it as
                // ours if its preceding length and digest authenticate the data.
                // Unrelated legacy/third-party suffix bytes are preserved.
                for (int n = Math.Min(Magic.Length - 1, count); n >= 1; n--)
                {
                    if (!EndsWithMagic(tail, n) || length < LengthSize + DigestSize + n) continue;
                    long headerAt = length - LengthSize - DigestSize - n;
                    stream.Position = headerAt;
                    byte[] header = new byte[LengthSize + DigestSize];
                    ReadFully(stream, header);
                    if (VerifiedPayload(stream, headerAt, header, false) != null)
                        throw new IOException("Truncated bus save footer signature.");
                }
                return null;
            }
            if (count < FooterSize) throw new IOException("Truncated bus save footer.");
            return VerifiedPayload(stream, length - FooterSize, tail, true);
        }

        static byte[] VerifiedPayload(Stream stream, long headerAt, byte[] header, bool required)
        {
            long length = 0;
            for (int i = LengthSize - 1; i >= 0; i--)
                length = unchecked((length << 8) | header[i]);
            if (length < 0 || length > MaximumPayloadBytes || length > headerAt)
            {
                if (required) throw new IOException("Invalid bus save payload length.");
                return null;
            }
            byte[] data = new byte[(int)length];
            stream.Position = headerAt - length;
            ReadFully(stream, data);
            byte[] digest;
            using (SHA256 sha = SHA256.Create()) digest = sha.ComputeHash(data);
            for (int i = 0; i < digest.Length; i++)
            {
                if (digest[i] == header[LengthSize + i]) continue;
                if (required) throw new IOException("Invalid bus save payload checksum.");
                return null;
            }
            return data;
        }

        static bool EndsWithMagic(byte[] tail, int prefixLength)
        {
            if (tail.Length < prefixLength) return false;
            int start = tail.Length - prefixLength;
            for (int i = 0; i < prefixLength; i++)
                if (tail[start + i] != Magic[i]) return false;
            return true;
        }

        static void ReadFully(Stream stream, byte[] bytes)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = stream.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new EndOfStreamException("Truncated bus save data.");
                offset += read;
            }
        }
    }
}
