using Godot;

namespace Framedash
{
    public sealed class EventBuffer
    {
        private readonly TelemetryEvent[] _buffer;
        private readonly object _lock = new object();
        private int _head;
        private int _tail;
        private int _count;
        private int _droppedCount;
        public static readonly int DefaultCapacity = 10000;
        private const int DropLogInterval = 100;

        public int Count
        {
            get { lock (_lock) return _count; }
        }

        public int Capacity => _buffer.Length;

        public EventBuffer(int capacity)
        {
            if (capacity <= 0)
            {
                GD.PushWarning($"[Framedash] EventBuffer capacity must be > 0. Using default {DefaultCapacity}.");
                capacity = DefaultCapacity;
            }
            _buffer = new TelemetryEvent[capacity];
        }

        public void Enqueue(TelemetryEvent evt)
        {
            int droppedSoFar = 0;
            lock (_lock)
            {
                _buffer[_tail] = evt;
                _tail = (_tail + 1) % _buffer.Length;

                if (_count == _buffer.Length)
                {
                    _head = (_head + 1) % _buffer.Length;
                    _droppedCount++;
                    if (_droppedCount % DropLogInterval == 1) droppedSoFar = _droppedCount;
                }
                else
                {
                    _count++;
                }
            }

            // Loggers run synchronously and a game logger may call Track, which takes this lock.
            if (droppedSoFar > 0)
            {
                GD.PushWarning($"[Framedash] Event buffer full - {droppedSoFar} event(s) dropped so far.");
            }
        }

        public TelemetryEvent[] DequeueLeading(long maxEstimatedBytes)
        {
            lock (_lock)
            {
                if (_count == 0) return System.Array.Empty<TelemetryEvent>();

                int taken = FlushChunkPolicy.LeadingCount(_buffer, _head, _count, maxEstimatedBytes);
                var result = new TelemetryEvent[taken];
                for (int i = 0; i < taken; i++)
                {
                    int idx = (_head + i) % _buffer.Length;
                    result[i] = _buffer[idx];
                    _buffer[idx] = default;
                }

                _head = (_head + taken) % _buffer.Length;
                _count -= taken;

                return result;
            }
        }

        public TelemetryEvent[] DequeueAll()
        {
            lock (_lock)
            {
                if (_count == 0) return System.Array.Empty<TelemetryEvent>();

                var result = new TelemetryEvent[_count];
                for (int i = 0; i < _count; i++)
                {
                    int idx = (_head + i) % _buffer.Length;
                    result[i] = _buffer[idx];
                    _buffer[idx] = default;
                }

                _head = 0;
                _tail = 0;
                _count = 0;

                return result;
            }
        }
    }
}
