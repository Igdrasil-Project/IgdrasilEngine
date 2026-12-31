using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IgdrasilManagedBootstrap;

// Steamworks flat API for the managed bootstrap. The native launcher has already closed its session.
internal sealed class SteamSession : IDisposable
{
    private const string Library = "igdrasil_steam";
    private readonly IntPtr _user;
    private uint _handle;

    internal SteamSession(string directory)
    {
        var path = Path.Combine(directory, OperatingSystem.IsWindows() ? "steam_api64.dll" : "libsteam_api.so");
        var library = NativeLibrary.Load(path);
        NativeLibrary.SetDllImportResolver(typeof(SteamSession).Assembly, (name, _, _) =>
            name == Library ? library : IntPtr.Zero);
        if (SteamAPI_InitFlat(IntPtr.Zero) != 0) throw new InvalidOperationException("Steam initialization failed.");
        _user = SteamAPI_SteamUser_v023();
        if (_user == IntPtr.Zero || Id == 0)
        {
            SteamAPI_Shutdown();
            throw new InvalidOperationException("Steam account unavailable.");
        }
        SteamAPI_ManualDispatch_Init();
    }

    internal ulong Id => SteamAPI_ISteamUser_GetSteamID(_user);

    internal string? Ticket(string identity)
    {
        if (!SteamAPI_ISteamUser_BLoggedOn(_user)) return null;
        _handle = SteamAPI_ISteamUser_GetAuthTicketForWebApi(_user, identity);
        if (_handle == 0) throw new InvalidOperationException("Steam rejected the ticket request.");
        var pipe = SteamAPI_GetHSteamPipe();
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(10))
        {
            SteamAPI_ManualDispatch_RunFrame(pipe);
            while (SteamAPI_ManualDispatch_GetNextCallback(pipe, out var message))
            {
                try
                {
                    // GetTicketForWebApiResponse_t (k_iSteamUserCallbacks + 68).
                    if (message.Type != 168 || message.Size < 12 ||
                        (uint)Marshal.ReadInt32(message.Data) != _handle) continue;
                    var result = Marshal.ReadInt32(message.Data, 4);
                    if (result is 3 or 16 or 20) return null; // NoConnection, Timeout, ServiceUnavailable
                    var length = Marshal.ReadInt32(message.Data, 8);
                    if (result != 1 || length is <= 0 or > 2560 || length > message.Size - 12)
                        throw new InvalidOperationException($"Steam ticket failed ({result}).");
                    var bytes = new byte[length];
                    Marshal.Copy(message.Data + 12, bytes, 0, length);
                    return Convert.ToHexString(bytes);
                }
                finally { SteamAPI_ManualDispatch_FreeLastCallback(pipe); }
            }
            Thread.Sleep(20);
        }
        return null;
    }

    public void Dispose()
    {
        if (_handle != 0) SteamAPI_ISteamUser_CancelAuthTicket(_user, _handle);
        SteamAPI_Shutdown();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Callback
    {
        public int User;
        public int Type;
        public IntPtr Data;
        public int Size;
    }

    [DllImport(Library)] private static extern int SteamAPI_InitFlat(IntPtr error);
    [DllImport(Library)] private static extern void SteamAPI_Shutdown();
    [DllImport(Library)] private static extern IntPtr SteamAPI_SteamUser_v023();
    [DllImport(Library)] private static extern ulong SteamAPI_ISteamUser_GetSteamID(IntPtr user);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SteamAPI_ISteamUser_BLoggedOn(IntPtr user);
    [DllImport(Library)] private static extern uint SteamAPI_ISteamUser_GetAuthTicketForWebApi(IntPtr user, string identity);
    [DllImport(Library)] private static extern void SteamAPI_ISteamUser_CancelAuthTicket(IntPtr user, uint handle);
    [DllImport(Library)] private static extern int SteamAPI_GetHSteamPipe();
    [DllImport(Library)] private static extern void SteamAPI_ManualDispatch_Init();
    [DllImport(Library)] private static extern void SteamAPI_ManualDispatch_RunFrame(int pipe);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SteamAPI_ManualDispatch_GetNextCallback(int pipe, out Callback message);
    [DllImport(Library)] private static extern void SteamAPI_ManualDispatch_FreeLastCallback(int pipe);
}
