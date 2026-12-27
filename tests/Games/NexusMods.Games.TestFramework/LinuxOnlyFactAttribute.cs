using Xunit;

namespace NexusMods.Games.TestFramework;

/// <summary>
/// A test of a feature that only exists on Linux, such as Wine prefixes or Protontricks. It is skipped elsewhere.
/// </summary>
public sealed class LinuxOnlyFactAttribute : FactAttribute
{
    public LinuxOnlyFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
            Skip = "Linux only";
    }
}
