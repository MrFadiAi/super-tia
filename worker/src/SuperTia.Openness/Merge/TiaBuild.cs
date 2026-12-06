namespace SuperTia.Openness.Merge;

/// <summary>
/// The TIA Portal version this worker is built for (the Openness assemblies it was compiled against). TiaMerge
/// was written for V18 only; its texts that named V18 name this version instead.
/// </summary>
public static class TiaBuild
{
    public static int Major
    {
        get
        {
#if LEGACY_TIA_V16
            return 16;
#elif LEGACY_TIA
            return 18;
#else
            return 21;
#endif
        }
    }

    /// <summary>"V16", "V18" or "V21".</summary>
    public static string Name => "V" + Major;

    /// <summary>True when this version has WinCC Unified panels that a program can read and write (V17 and later).</summary>
    public static bool HasHmiUnified
    {
        get
        {
#if LEGACY_TIA_V16
            return false;
#else
            return true;
#endif
        }
    }
}
