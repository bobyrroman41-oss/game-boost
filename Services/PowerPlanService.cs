using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace GameBoost.Services;

public sealed class PowerPlanService
{
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    public Guid GetActive()
    {
        var status = PowerGetActiveScheme(IntPtr.Zero, out var pointer);
        if (status != 0 || pointer == IntPtr.Zero)
        {
            throw new Win32Exception((int)status);
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    public string GetName(Guid scheme)
    {
        uint size = 2048;
        var buffer = new byte[size];
        var status = PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size);
        if (status != 0 || size < 2)
        {
            return scheme.ToString("D");
        }

        var count = (int)Math.Min(size, (uint)buffer.Length);
        return Encoding.Unicode.GetString(buffer, 0, count).TrimEnd('\0', ' ');
    }

    public Guid ActivateHighPerformance()
    {
        var ultimate = TryActivate(UltimatePerformance);
        if (ultimate is Guid strongest)
        {
            return strongest;
        }

        var schemes = EnumerateSchemes();
        if (schemes.Contains(HighPerformance))
        {
            SetActive(HighPerformance);
            return HighPerformance;
        }

        var source = HighPerformance;
        var status = PowerDuplicateScheme(IntPtr.Zero, ref source, out var createdPointer);
        if (status != 0 || createdPointer == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "Схема «Высокая производительность» не найдена, и Windows не дала создать её копию.");
        }

        try
        {
            var created = Marshal.PtrToStructure<Guid>(createdPointer);
            SetActive(created);
            return created;
        }
        finally
        {
            LocalFree(createdPointer);
        }
    }

    private Guid? TryActivate(Guid source)
    {
        var schemes = EnumerateSchemes();
        if (schemes.Contains(source))
        {
            SetActive(source);
            return source;
        }

        var copy = source;
        var status = PowerDuplicateScheme(IntPtr.Zero, ref copy, out var createdPointer);
        if (status != 0 || createdPointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var created = Marshal.PtrToStructure<Guid>(createdPointer);
            SetActive(created);
            return created;
        }
        finally
        {
            LocalFree(createdPointer);
        }
    }

    public void SetActive(Guid scheme)
    {
        var status = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
        if (status != 0)
        {
            throw new Win32Exception((int)status);
        }
    }

    private static HashSet<Guid> EnumerateSchemes()
    {
        var result = new HashSet<Guid>();
        uint index = 0;
        while (true)
        {
            uint size = 16;
            var buffer = new byte[16];
            var status = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, index, buffer, ref size);
            if (status == ErrorNoMoreItems)
            {
                break;
            }

            if (status != 0)
            {
                break;
            }

            result.Add(new Guid(buffer));
            index++;
        }

        return result;
    }

    private const uint AccessScheme = 16;
    private const uint ErrorNoMoreItems = 259;

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
    private static extern uint PowerReadFriendlyName(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        IntPtr subGroup,
        IntPtr powerSetting,
        byte[] buffer,
        ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(
        IntPtr rootPowerKey,
        IntPtr schemeGuid,
        IntPtr subGroup,
        uint accessFlags,
        uint index,
        byte[] buffer,
        ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerDuplicateScheme(IntPtr rootPowerKey, ref Guid source, out IntPtr destination);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}
