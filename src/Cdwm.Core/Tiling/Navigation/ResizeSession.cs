using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

public sealed class ResizeSession
{
    public const int StartAmount = 10;
    public const int Increment = 2;
    public const int MaxAmount = 20;

    private int _amount = StartAmount;
    private Direction? _last;

    public int NextAmount(Direction dir)
    {
        if (_last != dir)
        {
            _amount = StartAmount;
            _last = dir;
        }

        _amount = Math.Min(_amount + Increment, MaxAmount);
        return _amount;
    }

    public void Reset()
    {
        _amount = StartAmount;
        _last = null;
    }
}
