using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Interop;

internal static partial class Native
{
    internal const string Hid = "hid.dll";

    internal const ushort HID_USAGE_PAGE_DIGITIZER = 0x0D;
    internal const ushort HID_USAGE_DIGITIZER_TOUCH_PAD = 0x05;
    internal const uint RID_HEADER = 0x10000005;
    internal const uint RIDI_PREPARSEDDATA = 0x20000005;
    internal const uint RIM_TYPEHID = 2;
    internal const short HidpInput = 0;
    internal const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public unsafe fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    // Only the fields read here are named; the size (72 bytes) and offsets follow HIDP_VALUE_CAPS on x64.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    internal struct HIDP_VALUE_CAPS
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(40)] public int LogicalMin;
        [FieldOffset(44)] public int LogicalMax;
        [FieldOffset(56)] public ushort Usage;
    }

    [LibraryImport(User32, SetLastError = true)]
    internal static unsafe partial uint GetRawInputDeviceInfoW(nint device, uint command, void* data, ref uint size);

    [LibraryImport(Hid)]
    internal static unsafe partial int HidP_GetCaps(nint preparsed, HIDP_CAPS* caps);

    [LibraryImport(Hid)]
    internal static unsafe partial int HidP_GetValueCaps(
        short reportType, HIDP_VALUE_CAPS* caps, ref ushort length, nint preparsed);

    [LibraryImport(Hid)]
    internal static unsafe partial int HidP_GetUsageValue(
        short reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value,
        nint preparsed, byte* report, uint reportLength);

    [LibraryImport(Hid)]
    internal static unsafe partial int HidP_GetUsages(
        short reportType, ushort usagePage, ushort linkCollection, ushort* usages, ref uint usageLength,
        nint preparsed, byte* report, uint reportLength);
}
