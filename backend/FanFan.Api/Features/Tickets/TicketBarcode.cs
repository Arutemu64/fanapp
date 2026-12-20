using System.Security.Cryptography;

namespace FanFan.Api.Features.Tickets;

public static class TicketBarcode
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const string Prefix = "FAN-";
    private const int BodyLength = 6;

    public static string Generate()
    {
        Span<char> buffer = stackalloc char[Prefix.Length + BodyLength];
        Prefix.CopyTo(buffer);
        for (var i = 0; i < BodyLength; i++)
        {
            buffer[Prefix.Length + i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(buffer);
    }

    public static string Normalize(string raw)
    {
        var barcode = raw.Trim();
        if (!barcode.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return barcode;
        }

        var body = barcode[Prefix.Length..]
            .ToUpperInvariant()
            .Replace('I', '1')
            .Replace('L', '1')
            .Replace('O', '0');
        return Prefix + body;
    }
}
