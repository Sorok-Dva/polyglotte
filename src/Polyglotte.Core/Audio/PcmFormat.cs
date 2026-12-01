namespace Polyglotte.Core.Audio;

public enum PcmEncoding { Int16, Float32 }

public record PcmFormat(int SampleRate, int Channels, PcmEncoding Encoding);
