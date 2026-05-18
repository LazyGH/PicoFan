namespace PicoFan.Core.Protocol;

public sealed class SequenceTracker
{
    private readonly HashSet<uint> _recent = [];
    private readonly Queue<uint> _order = [];

    public bool Accept(uint sequence)
    {
        if (!_recent.Add(sequence))
        {
            return false;
        }

        _order.Enqueue(sequence);
        while (_order.Count > 128)
        {
            _recent.Remove(_order.Dequeue());
        }

        return true;
    }
}
