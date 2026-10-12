namespace Monitoring.Shared.Protocol;

public static class ProtocolConstants
{
    public const byte MagicFirst = (byte)'M';
    public const byte MagicSecond = (byte)'S';
    public const byte Version = 1;

    public const int HeaderSize = 37;
    public const int SeriesSectionSize = 13;
    public const int RawPointSize = 16;
}
