using System.Runtime.InteropServices;

namespace AstroForge.CrossPlatform.Views;

/// <summary>How things move, and whether they should.</summary>
internal static class Motion
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint update);

    /// <summary>Animations are off in the system.</summary>
    public static bool OffInSystem { get; } = PrefersReduced();
    /// <summary>The person turned them off in the settings, or a check wants everything in its place at once.</summary>
    public static bool Off { get; set; }
    public static bool Reduced => Off || OffInSystem;

    private static bool PrefersReduced()
    {
        try { return OperatingSystem.IsWindows() && SystemParametersInfo(0x1042, 0, out var animations, 0) && animations == 0; }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    /// <summary>Leaves slowly, arrives slowly.</summary>
    public static float InOut(float at) => at <= 0 ? 0 : at >= 1 ? 1 : at < 0.5f ? 4 * at * at * at : 1 - MathF.Pow(-2 * at + 2, 3) / 2;
    /// <summary>Leaves at once, arrives slowly.</summary>
    public static float Out(double at) => at <= 0 ? 0 : at >= 1 ? 1 : 1 - MathF.Pow(1 - (float)at, 4);
}
