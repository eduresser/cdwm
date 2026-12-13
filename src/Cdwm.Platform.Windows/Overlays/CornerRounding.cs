using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Overlays;

// Windows 11 rounds window corners only when DWM composes on a real GPU: on the Microsoft Basic Render Driver
// (virtual machines without a graphics driver) every window keeps square corners, whatever it asks for.
public static class CornerRounding
{
    private const uint MicrosoftVendor = 0x1414;
    private const uint BasicRenderDriver = 0x8C;
    private const int EnumAdapters1Slot = 12;
    private const int GetDesc1Slot = 10;
    private static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

    // The first adapter is the one DWM composes on. Unreadable → assume Windows' normal rounding.
    public static unsafe bool SystemRoundsWindows()
    {
        nint factory = 0;
        nint adapter = 0;
        try
        {
            var iid = IID_IDXGIFactory1;
            if (CreateDXGIFactory1(&iid, &factory) < 0 || factory == 0)
                return true;

            var enumAdapters = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[EnumAdapters1Slot];
            if (enumAdapters(factory, 0, &adapter) < 0 || adapter == 0)
                return true;

            AdapterDesc1 desc;
            var getDesc = (delegate* unmanaged[Stdcall]<nint, AdapterDesc1*, int>)(*(nint**)adapter)[GetDesc1Slot];
            if (getDesc(adapter, &desc) < 0)
                return true;
            return !(desc.VendorId == MicrosoftVendor && desc.DeviceId == BasicRenderDriver);
        }
        catch (Exception)
        {
            return true;
        }
        finally
        {
            if (adapter != 0)
                Marshal.Release(adapter);
            if (factory != 0)
                Marshal.Release(factory);
        }
    }

    [DllImport("dxgi.dll")]
    private static extern unsafe int CreateDXGIFactory1(Guid* riid, nint* factory);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }
}
