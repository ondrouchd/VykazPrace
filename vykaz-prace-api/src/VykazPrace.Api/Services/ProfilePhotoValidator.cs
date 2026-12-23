namespace VykazPrace.Api;

public static class ProfilePhotoValidator
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxRequestBytes = MaxBytes + 64 * 1024;
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static bool TryGetContentType(ReadOnlySpan<byte> bytes, out string contentType)
    {
        contentType = "";
        if (bytes.Length < 24)
            return false;
        if (bytes.StartsWith(PngSignature) &&
            bytes.Slice(12, 4).SequenceEqual("IHDR"u8) &&
            ValidDimensions(ReadBigEndian(bytes.Slice(16, 4)), ReadBigEndian(bytes.Slice(20, 4))) &&
            bytes.Length >= 33 && bytes[^8..].SequenceEqual(new byte[] { 73, 69, 78, 68, 174, 66, 96, 130 }))
        {
            contentType = "image/png";
            return true;
        }

        if (bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[^2] == 0xff && bytes[^1] == 0xd9 &&
            HasJpegDimensions(bytes))
        {
            contentType = "image/jpeg";
            return true;
        }
        return false;
    }

    private static bool HasJpegDimensions(ReadOnlySpan<byte> bytes)
    {
        var index = 2;
        while (index < bytes.Length - 4)
        {
            if (bytes[index++] != 0xff) return false;
            while (index < bytes.Length && bytes[index] == 0xff) index++;
            if (index >= bytes.Length) return false;
            var marker = bytes[index++];
            if (marker is 0xd8 or 0xd9 || marker is >= 0xd0 and <= 0xd7 or 0x01) continue;
            if (index + 2 > bytes.Length) return false;
            var segmentLength = bytes[index] * 256 + bytes[index + 1];
            if (segmentLength < 2 || index + segmentLength > bytes.Length) return false;
            if (marker is >= 0xc0 and <= 0xc3 or >= 0xc5 and <= 0xc7 or >= 0xc9 and <= 0xcb or >= 0xcd and <= 0xcf)
            {
                if (segmentLength < 7) return false;
                var height = bytes[index + 3] * 256 + bytes[index + 4];
                var width = bytes[index + 5] * 256 + bytes[index + 6];
                return ValidDimensions(width, height);
            }
            index += segmentLength;
        }
        return false;
    }

    private static bool ValidDimensions(int width, int height) =>
        width is > 0 and <= 4096 && height is > 0 and <= 4096 && (long)width * height <= 16_000_000;

    private static int ReadBigEndian(ReadOnlySpan<byte> value) =>
        (value[0] << 24) | (value[1] << 16) | (value[2] << 8) | value[3];
}
