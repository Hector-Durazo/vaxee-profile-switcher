namespace VaxeeProfileSwitcher;

internal static class CompetitiveModeProtocol
{
    private const byte CompetitiveMode = 0x01;
    private const byte StandardMode = 0x02;

    public static bool TryParse(string value, out bool competitiveEnabled)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "competitive":
            case "on":
            case "1":
                competitiveEnabled = true;
                return true;

            case "standard":
            case "off":
            case "0":
                competitiveEnabled = false;
                return true;

            default:
                competitiveEnabled = false;
                return false;
        }
    }

    public static IReadOnlyList<byte[]> CreateTransaction(bool competitiveEnabled)
    {
        var mode = competitiveEnabled ? CompetitiveMode : StandardMode;
        return new[]
        {
            PollingRateProtocol.CreatePayload(0xA5, 0x14, 0x02, 0x01, mode)
        };
    }
}
