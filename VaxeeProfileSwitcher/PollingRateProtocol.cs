namespace VaxeeProfileSwitcher;

internal static class PollingRateProtocol
{
    public const byte ReportId = 0x0E;
    public const int WebHidPayloadLength = 63;

    public static bool TryGetRateCode(string value, out int rate, out byte code)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "1000":
            case "1k":
                rate = 1000;
                code = 0x02;
                return true;

            case "8000":
            case "8k":
                rate = 8000;
                code = 0x05;
                return true;

            default:
                rate = 0;
                code = 0;
                return false;
        }
    }

    public static IReadOnlyList<byte[]> CreateTransaction(byte rateCode)
    {
        return new[]
        {
            CreatePayload(0xA5, 0x07, 0x02, 0x01, rateCode),
            CreatePayload(0xA5, 0x07, 0x01, 0x01, 0x00),
            CreatePayload(0xA5, 0x08, 0x01, 0x02, 0x00)
        };
    }

    public static void PrintTransaction(IReadOnlyList<byte[]> reports)
    {
        for (var index = 0; index < reports.Count; index++)
        {
            Console.WriteLine($"  {index + 1}: report 0x{ReportId:X2}, payload {Convert.ToHexString(reports[index])}");
        }
    }

    internal static byte[] CreatePayload(params byte[] prefix)
    {
        var payload = new byte[WebHidPayloadLength];
        prefix.CopyTo(payload, 0);
        return payload;
    }
}
