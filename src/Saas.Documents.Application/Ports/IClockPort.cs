namespace Saas.Documents.Application.Ports;

public interface IClockPort
{
    DateTimeOffset UtcNow { get; }
}
