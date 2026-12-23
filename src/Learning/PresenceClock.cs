using System;

namespace AutoPalace.Learning;

/// <summary>When the site has to hear about the run: at once when it starts or stops, then every 2 minutes while it's going.</summary>
public sealed class PresenceClock
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(2);

    /// <summary>After a start or a stop the site didn't get.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromSeconds(10);

    private volatile bool told;
    private DateTime triedAt = DateTime.MinValue;

    /// <summary>The last try got through (or there was none), so a change doesn't have to wait for the retry.</summary>
    private volatile bool gotThrough = true;

    public bool Due(bool running, DateTime now)
    {
        var since = now - triedAt;
        if (!gotThrough && since < Retry) return false;
        return running != told || (running && since >= Every);
    }

    public void Tried(DateTime now)
    {
        triedAt = now;
        gotThrough = false;
    }

    public void Told(bool running)
    {
        told = running;
        gotThrough = true;
    }
}
