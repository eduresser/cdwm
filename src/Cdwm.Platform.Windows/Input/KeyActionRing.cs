using Cdwm.Core.Input;

namespace Cdwm.Platform.Windows.Input;

// Single producer (hook thread) / single consumer (window-manager thread), lock-free and allocation-free.
// When full the producer overwrites the oldest entry; per-slot sequence numbers let the consumer detect it.
public sealed class KeyActionRing : IKeyActionSink
{
    public const int Capacity = 256;
    private const int IndexMask = Capacity - 1;

    private struct Slot
    {
        public long Sequence;
        public KeyAction Action;
    }

    private readonly Slot[] _slots = new Slot[Capacity];
    private readonly Action? _posted;
    private long _written;
    private long _read;
    private long _dropped;

    // `posted` runs on the hook thread after every action: it must be cheap and must not allocate or block.
    public KeyActionRing(Action? posted = null)
    {
        _posted = posted;
    }

    public void Post(in KeyAction action)
    {
        var position = _written;
        if (position - Volatile.Read(ref _read) >= Capacity)
            Interlocked.Increment(ref _dropped);

        ref var slot = ref _slots[position & IndexMask];
        Interlocked.Exchange(ref slot.Sequence, -(position + 1));
        slot.Action = action;
        Volatile.Write(ref slot.Sequence, position + 1);
        Volatile.Write(ref _written, position + 1);
        _posted?.Invoke();
    }

    public bool TryTake(out KeyAction action)
    {
        var read = _read;
        while (true)
        {
            var written = Volatile.Read(ref _written);
            if (read >= written)
            {
                Volatile.Write(ref _read, read);
                action = default;
                return false;
            }

            if (written - read > Capacity)
                read = written - Capacity;

            ref var slot = ref _slots[read & IndexMask];
            var before = Volatile.Read(ref slot.Sequence);
            var value = slot.Action;
            Interlocked.MemoryBarrier();
            var after = Volatile.Read(ref slot.Sequence);
            read++;
            if (before == read && after == before)
            {
                Volatile.Write(ref _read, read);
                action = value;
                return true;
            }
        }
    }

    // Number of actions overwritten before they were taken since the previous call.
    public long TakeDroppedCount() => Interlocked.Exchange(ref _dropped, 0);
}
