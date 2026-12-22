using System.Runtime.InteropServices;

namespace BlurEditor.Services;

public static class PowerService
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;

    /// <summary>
    /// Stops Windows from going to sleep by itself in the middle of a long export. The screen may still turn off. Windows ties
    /// the request to the calling thread, so turn it on and off from the UI thread; it also ends when the app does.
    /// </summary>
    public static void KeepAwake(bool on) => _ = SetThreadExecutionState(on ? Continuous | SystemRequired : Continuous);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
