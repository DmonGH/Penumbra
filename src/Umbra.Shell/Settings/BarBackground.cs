namespace Umbra.Shell.Settings;

/// <summary>What is behind the bar's content.</summary>
internal enum BarBackground
{
    /// <summary>Unlit pixels. The default, and the point of the bar.</summary>
    Black,

    /// <summary>The desktop as it is.</summary>
    Transparent,

    /// <summary>The desktop, blurred.</summary>
    Frosted,
}
