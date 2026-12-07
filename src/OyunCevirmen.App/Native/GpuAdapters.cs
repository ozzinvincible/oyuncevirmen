using System.Runtime.InteropServices;

namespace OyunCevirmen.App.Native;

/// <summary>
/// DirectML'e verilecek ekran kartı sırası. DirectML'in "0" numarası Windows'un ilk bağdaştırıcısıdır; bu, işlemcinin
/// içindeki grafik, Parsec gibi sanal ekranlar ya da USB ekranlar olabilir. Burada en çok ayrık belleği olan gerçek kart seçilir.
/// </summary>
public static class GpuAdapters
{
    public sealed record Adapter(int Index, string Name, uint VendorId, ulong DedicatedMemory)
    {
        public string Vendor => VendorId switch { 0x10DE => "NVIDIA", 0x1002 => "AMD", 0x8086 => "Intel", _ => "" };
    }

    private static IReadOnlyList<Adapter>? _cache;

    public static IReadOnlyList<Adapter> List()
    {
        if (_cache is not null) return _cache;
        var list = new List<Adapter>();
        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref iid, out var obj) != 0 || obj is not IDXGIFactory1 factory) return _cache = list;
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    if (factory.EnumAdapters1(i, out var adapter) != 0 || adapter is null) break;
                    try
                    {
                        if (adapter.GetDesc1(out var d) == 0 && (d.Flags & 2) == 0) // 2 = DXGI_ADAPTER_FLAG_SOFTWARE
                            list.Add(new Adapter((int)i, d.Description, d.VendorId, (ulong)d.DedicatedVideoMemory));
                    }
                    finally { Marshal.ReleaseComObject(adapter); }
                }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch (Exception e)
        {
            Services.Log.Error("Ekran kartı listesi", e);
        }
        return _cache = list;
    }

    /// <summary>Hesaplama için en uygun kart (en çok ayrık bellek; NVIDIA eşitlikte önde). Bulunamazsa 0.</summary>
    public static Adapter? Best() =>
        List().Where(a => a.DedicatedMemory >= 512UL * 1024 * 1024)
              .OrderByDescending(a => a.DedicatedMemory)
              .ThenByDescending(a => a.VendorId == 0x10DE)
              .FirstOrDefault();

    public static int BestIndex() => Best()?.Index ?? 0;

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        // IDXGIObject
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        // IDXGIFactory
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        // IDXGIFactory1
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1? adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        // IDXGIObject
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        // IDXGIAdapter
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        // IDXGIAdapter1
        [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
    }
}
