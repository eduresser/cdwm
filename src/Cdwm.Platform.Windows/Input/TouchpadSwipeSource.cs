using System.Runtime.InteropServices;
using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Input;

// Reads Precision Touchpad reports (raw input, digitizer/touch pad) and turns a three-finger horizontal swipe into a
// workspace action. Windows handles the swipe itself and never shows it to the keyboard hook; this only sees it.
internal sealed unsafe class TouchpadSwipeSource : IDisposable
{
    private const ushort UsageTipSwitch = 0x42;
    private const ushort UsageContactId = 0x51;
    private const ushort UsageContactCount = 0x54;
    private const ushort UsagePageGeneric = 0x01;
    private const ushort UsageX = 0x30;
    private const ushort UsageY = 0x31;

    private readonly IKeyActionSink _sink;
    private readonly Action<string> _log;
    private readonly Dictionary<nint, Pad?> _pads = [];

    public TouchpadSwipeSource(IKeyActionSink sink, Action<string> log)
    {
        _sink = sink;
        _log = log;
    }

    public static bool Register(nint window, uint flags)
    {
        var device = new Native.RAWINPUTDEVICE
        {
            usUsagePage = Native.HID_USAGE_PAGE_DIGITIZER,
            usUsage = Native.HID_USAGE_DIGITIZER_TOUCH_PAD,
            dwFlags = flags,
            hwndTarget = window,
        };
        return Native.RegisterRawInputDevices(&device, 1, (uint)sizeof(Native.RAWINPUTDEVICE));
    }

    public void OnRawInput(nint rawInput, nint deviceHandle)
    {
        uint size = 0;
        if (Native.GetRawInputData(rawInput, Native.RID_INPUT, null, ref size, (uint)sizeof(Native.RAWINPUTHEADER)) != 0
            || size == 0)
            return;

        var buffer = new byte[size];
        fixed (byte* data = buffer)
        {
            var read = Native.GetRawInputData(
                rawInput, Native.RID_INPUT, data, ref size, (uint)sizeof(Native.RAWINPUTHEADER));
            if (read == uint.MaxValue)
                return;

            var headerSize = sizeof(Native.RAWINPUTHEADER);
            var sizeHid = *(uint*)(data + headerSize);
            var count = *(uint*)(data + headerSize + 4);
            var reports = data + headerSize + 8;
            if (sizeHid == 0 || headerSize + 8 + (long)sizeHid * count > size)
                return;

            var pad = PadFor(deviceHandle);
            if (pad is null)
                return;

            for (var i = 0u; i < count; i++)
                pad.Handle(reports + i * sizeHid, sizeHid, _sink);
        }
    }

    public void Dispose()
    {
        foreach (var pad in _pads.Values)
            pad?.Free();
        _pads.Clear();
    }

    private Pad? PadFor(nint device)
    {
        if (_pads.TryGetValue(device, out var known))
            return known;

        Pad? pad = null;
        try
        {
            pad = Pad.Create(device);
        }
        catch (Exception ex)
        {
            _log($"touchpad: could not read device ({ex.GetType().Name}: {ex.Message})");
        }

        _log(pad is null ? "touchpad: device has no usable contact reports, swipes ignored" : "touchpad: swipe detection on");
        _pads[device] = pad;
        return pad;
    }

    private sealed class Pad
    {
        private readonly GCHandle _preparsed;
        private readonly ushort[] _fingerLinks;
        private readonly ushort _countLink;
        private readonly SwipeDetector _detector;
        private readonly Dictionary<uint, TouchContact> _active = [];
        private bool _closedTaskView;

        private Pad(GCHandle preparsed, ushort[] fingerLinks, ushort countLink, int width, int height)
        {
            _preparsed = preparsed;
            _fingerLinks = fingerLinks;
            _countLink = countLink;
            _detector = new SwipeDetector(width, height);
        }

        private nint Preparsed => _preparsed.AddrOfPinnedObject();

        public static Pad? Create(nint device)
        {
            uint size = 0;
            Native.GetRawInputDeviceInfoW(device, Native.RIDI_PREPARSEDDATA, null, ref size);
            if (size == 0)
                return null;

            var bytes = new byte[size];
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                fixed (byte* p = bytes)
                {
                    if (Native.GetRawInputDeviceInfoW(device, Native.RIDI_PREPARSEDDATA, p, ref size) == uint.MaxValue)
                    {
                        handle.Free();
                        return null;
                    }
                }

                var preparsed = handle.AddrOfPinnedObject();
                Native.HIDP_CAPS caps;
                if (Native.HidP_GetCaps(preparsed, &caps) != Native.HIDP_STATUS_SUCCESS || caps.NumberInputValueCaps == 0)
                {
                    handle.Free();
                    return null;
                }

                var valueCaps = new Native.HIDP_VALUE_CAPS[caps.NumberInputValueCaps];
                ushort length = caps.NumberInputValueCaps;
                fixed (Native.HIDP_VALUE_CAPS* vc = valueCaps)
                {
                    if (Native.HidP_GetValueCaps(Native.HidpInput, vc, ref length, preparsed) != Native.HIDP_STATUS_SUCCESS)
                    {
                        handle.Free();
                        return null;
                    }
                }

                var links = new List<ushort>();
                ushort countLink = 0;
                var hasCount = false;
                int xMax = 0, yMax = 0;
                for (var i = 0; i < length; i++)
                {
                    var c = valueCaps[i];
                    if (c.IsRange != 0)
                        continue;
                    if (c.UsagePage == UsagePageGeneric && c.Usage == UsageX)
                    {
                        links.Add(c.LinkCollection);
                        xMax = Math.Max(xMax, c.LogicalMax);
                    }
                    else if (c.UsagePage == UsagePageGeneric && c.Usage == UsageY)
                    {
                        yMax = Math.Max(yMax, c.LogicalMax);
                    }
                    else if (c.UsagePage == Native.HID_USAGE_PAGE_DIGITIZER && c.Usage == UsageContactCount)
                    {
                        countLink = c.LinkCollection;
                        hasCount = true;
                    }
                }

                if (links.Count == 0 || xMax <= 0 || yMax <= 0 || !hasCount)
                {
                    handle.Free();
                    return null;
                }

                return new Pad(handle, [.. links], countLink, xMax, yMax);
            }
            catch
            {
                if (handle.IsAllocated)
                    handle.Free();
                throw;
            }
        }

        public void Free()
        {
            if (_preparsed.IsAllocated)
                _preparsed.Free();
        }

        public void Handle(byte* report, uint length, IKeyActionSink sink)
        {
            var preparsed = Preparsed;
            if (Native.HidP_GetUsageValue(
                    Native.HidpInput, Native.HID_USAGE_PAGE_DIGITIZER, _countLink, UsageContactCount,
                    out var contactCount, preparsed, report, length) != Native.HIDP_STATUS_SUCCESS)
                return;

            // Reports carry the frame's contact count only in the first of its reports; later ones continue it.
            if (contactCount > 0)
                _active.Clear();

            var seen = false;
            foreach (var link in _fingerLinks)
            {
                if (!TipDown(link, preparsed, report, length))
                    continue;
                if (Native.HidP_GetUsageValue(Native.HidpInput, Native.HID_USAGE_PAGE_DIGITIZER, link, UsageContactId,
                        out var id, preparsed, report, length) != Native.HIDP_STATUS_SUCCESS
                    || Native.HidP_GetUsageValue(Native.HidpInput, UsagePageGeneric, link, UsageX,
                        out var x, preparsed, report, length) != Native.HIDP_STATUS_SUCCESS
                    || Native.HidP_GetUsageValue(Native.HidpInput, UsagePageGeneric, link, UsageY,
                        out var y, preparsed, report, length) != Native.HIDP_STATUS_SUCCESS)
                    continue;

                _active[id] = new TouchContact((int)x, (int)y);
                seen = true;
            }

            if (contactCount == 0 && !seen)
                _active.Clear();

            Span<TouchContact> contacts = stackalloc TouchContact[_active.Count];
            var n = 0;
            foreach (var contact in _active.Values)
                contacts[n++] = contact;

            var signal = _detector.Feed(contacts);
            if (contacts.Length == 0)
                _closedTaskView = false;

            // Three fingers landing on Task View close it; the rest of that touch makes and switches nothing.
            if (signal == SwipeSignal.ThreeFingersDown && !_closedTaskView && TaskViewOnScreen())
            {
                _closedTaskView = true;
                MaskKeyInjector.InjectEscape();
            }

            if (_closedTaskView)
                return;

            switch (signal)
            {
                case SwipeSignal.ThreeFingersDown:
                    sink.Post(new KeyAction(ActionKind.SwipePrepareWorkspaces));
                    break;
                case SwipeSignal.FingersLeft:
                    sink.Post(new KeyAction(ActionKind.SwipeNextWorkspace));
                    break;
                case SwipeSignal.FingersRight:
                    sink.Post(new KeyAction(ActionKind.SwipePreviousWorkspace));
                    break;
                case SwipeSignal.FingersVertical:
                    sink.Post(new KeyAction(ActionKind.SwipeCleanup));
                    break;
            }
        }

        // Task View (and Alt+Tab) is a Xaml island that holds the foreground while shown.
        private static bool TaskViewOnScreen()
        {
            var window = Native.GetForegroundWindow();
            if (window == 0)
                return false;

            const string taskView = "XamlExplorerHostIslandWindow";
            char* buffer = stackalloc char[taskView.Length + 2];
            var length = Native.GetClassNameW(window, buffer, taskView.Length + 2);
            return new ReadOnlySpan<char>(buffer, length).SequenceEqual(taskView);
        }

        private static bool TipDown(ushort link, nint preparsed, byte* report, uint length)
        {
            ushort* usages = stackalloc ushort[8];
            uint count = 8;
            if (Native.HidP_GetUsages(
                    Native.HidpInput, Native.HID_USAGE_PAGE_DIGITIZER, link, usages, ref count, preparsed, report, length)
                != Native.HIDP_STATUS_SUCCESS)
                return false;

            for (var i = 0; i < count; i++)
                if (usages[i] == UsageTipSwitch)
                    return true;
            return false;
        }
    }
}
