namespace Cdwm.Core.Input;

public interface IKeyActionSink
{
    void Post(in KeyAction action);
}
