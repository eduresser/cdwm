using System.Runtime.InteropServices;

namespace Cdwm.Platform.Windows.Windowing;

// The Windows colour picker (comdlg32 ChooseColor). Colours are 0xFFRRGGBB in and out.
public static partial class ColorDialog
{
    private const uint CC_RGBINIT = 0x1;
    private const uint CC_FULLOPEN = 0x2;
    private const uint CC_ANYCOLOR = 0x100;

    // Kept for the process lifetime, like the custom colours row of any Windows app.
    private static readonly int[] CustomColors = new int[16];

    // Null when the user cancels. Modal: returns once the dialog closes.
    public static uint? Pick(nint owner, uint initialArgb)
    {
        var custom = GCHandle.Alloc(CustomColors, GCHandleType.Pinned);
        try
        {
            var options = new ChooseColorOptions
            {
                StructSize = Marshal.SizeOf<ChooseColorOptions>(),
                Owner = owner,
                Result = ToColorRef(initialArgb),
                CustomColors = custom.AddrOfPinnedObject(),
                Flags = CC_RGBINIT | CC_FULLOPEN | CC_ANYCOLOR,
            };

            return ChooseColorW(ref options) ? FromColorRef(options.Result) : null;
        }
        finally
        {
            custom.Free();
        }
    }

    // COLORREF is 0x00BBGGRR.
    private static int ToColorRef(uint argb) =>
        (int)(((argb & 0xFF) << 16) | (argb & 0xFF00) | ((argb >> 16) & 0xFF));

    private static uint FromColorRef(int colorRef)
    {
        var c = (uint)colorRef;
        return 0xFF000000u | ((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF);
    }

    [LibraryImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChooseColorW(ref ChooseColorOptions options);

    [StructLayout(LayoutKind.Sequential)]
    private struct ChooseColorOptions
    {
        public int StructSize;
        public nint Owner;
        public nint Instance;
        public int Result;
        public nint CustomColors;
        public uint Flags;
        public nint CustomData;
        public nint Hook;
        public nint TemplateName;
    }
}
