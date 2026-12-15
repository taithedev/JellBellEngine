using System.Runtime.InteropServices;

namespace JellBell.Editor;

internal static class NativePhysics
{
    private const string Library = "jellbell_physics";
    private const int AbiVersion = 1;
    private const int MaxBodies = 1024;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Body(double x, double y, double z, double scale)
    {
        public readonly double X = x;
        public readonly double Y = y;
        public readonly double Z = z;
        public readonly double Scale = scale;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Environment(double centerX, double centerZ, double limit, double speed)
    {
        public readonly double CenterX = centerX;
        public readonly double CenterZ = centerZ;
        public readonly double Limit = limit;
        public readonly double Speed = speed;
    }

    private static readonly Lazy<bool> Loaded = new(() =>
    {
        try
        {
            if (ReadAbiVersion() != AbiVersion)
                throw new InvalidOperationException("This JellBell editor and its native physics library use different versions. Reinstall the full editor release.");
            if (Marshal.SizeOf<Body>() != 32 || Marshal.SizeOf<Environment>() != 32)
                throw new InvalidOperationException("This runtime does not support the JellBell physics data layout.");
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw MissingLibrary(ex);
        }
    });

    internal static void RequireAvailable() => _ = Loaded.Value;

    internal static Body Move(Body player, Environment arena, double dt, double horizontal, double vertical, Body[] solids)
    {
        RequireAvailable();
        ArgumentNullException.ThrowIfNull(solids);
        if (solids.Length > MaxBodies) throw new ArgumentException("Too many physics bodies.", nameof(solids));
        try
        {
            if (MoveCore(in player, in arena, dt, horizontal, vertical, solids, (uint)solids.Length, out var output) != 0)
                throw new InvalidOperationException("Native movement rejected an invalid physics frame.");
            return output;
        }
        catch (EntryPointNotFoundException ex) { throw MissingLibrary(ex); }
    }

    internal static void GoalContacts(Body player, Body[] goals, byte[] contacts)
    {
        RequireAvailable();
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(contacts);
        if (goals.Length > MaxBodies || contacts.Length < goals.Length || contacts.Length > MaxBodies)
            throw new ArgumentException("Physics goal buffers must hold at most 1024 goals and include one byte per goal.");
        try
        {
            if (GoalCore(in player, goals, (uint)goals.Length, contacts, (uint)contacts.Length) != 0)
                throw new InvalidOperationException("Native goal checking rejected an invalid physics frame.");
        }
        catch (EntryPointNotFoundException ex) { throw MissingLibrary(ex); }
    }

    private static InvalidOperationException MissingLibrary(Exception inner) => new(
        "JellBell's native physics library is missing or incompatible. Extract the complete editor or game ZIP and run it from that folder.", inner);

    [DllImport(Library, EntryPoint = "jb_physics_abi_version", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    private static extern int ReadAbiVersion();

    [DllImport(Library, EntryPoint = "jb_physics_move", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    private static extern int MoveCore(in Body player, in Environment arena, double dt,
        double horizontal, double vertical, [In] Body[] solids, uint solidCount, out Body output);

    [DllImport(Library, EntryPoint = "jb_physics_goals", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    private static extern int GoalCore(in Body player, [In] Body[] goals, uint goalCount, [In, Out] byte[] contacts, uint capacity);
}
