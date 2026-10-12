namespace Monitoring.Shared.Protocol;

public enum EnvelopeError
{
    None = 0,
    TooShort,
    BadMagic,
    UnsupportedVersion,
    UnknownAlgorithm,
    TruncatedSection,
    UnknownMetricKind,
    InvalidEpsilon,
    StreamBeyondBody,
    TrailingBytes,
    InvalidAnchorCount,
}
