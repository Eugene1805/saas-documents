using Saas.Documents.Application.Ports;

namespace Saas.Documents.Infrastructure.Security;

internal sealed class SystemClockAdapter : IClockPort
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
