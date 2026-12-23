using System.ComponentModel;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace MouseSar.Platform;

/// <summary>
/// Marks a connection's packets as audio and video. Wi-Fi gives those the air first, so somebody else's download does
/// not hold up the picture and the cursor. Windows ignores marks a program sets itself and only takes them from qWAVE.
/// </summary>
public static class NetworkPriority
{
    private const int AudioVideo = 3 /* QOSTrafficTypeAudioVideo */;
    private const uint NonAdaptive = 2 /* QOS_NON_ADAPTIVE_FLOW */;
    private static readonly Lazy<nint> Handle = new(() =>
    {
        var version = new QosVersion { Major = 1 };
        return QOSCreateHandle(ref version, out var handle) ? handle : throw new Win32Exception();
    });

    /// <summary>For as long as the (connected) socket is open.</summary>
    /// <returns>Why it could not be done, in which case the connection works as ever; null when it is done.</returns>
    public static string? Raise(Socket socket)
    {
        try
        {
            uint flow = 0;
            return QOSAddSocketToFlow(Handle.Value, socket.Handle, 0, AudioVideo, NonAdaptive, ref flow) ? null : new Win32Exception().Message;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or Win32Exception or ObjectDisposedException)
        {
            return e.Message; // Windows Server comes without it, and the service may be turned off
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QosVersion
    {
        public ushort Major, Minor;
    }

    [DllImport("qwave.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QOSCreateHandle(ref QosVersion version, out nint handle);

    [DllImport("qwave.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QOSAddSocketToFlow(nint handle, nint socket, nint destination, int trafficType, uint flags, ref uint flowId);
}
