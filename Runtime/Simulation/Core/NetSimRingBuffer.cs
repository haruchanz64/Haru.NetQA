using System;
using System.Collections.Generic;

namespace NetQAToolkit.Simulation.Core
{
    /// <summary>
    /// Fixed-capacity thread-safe ring buffer for rolling telemetry history.
    /// </summary>
    public sealed class NetSimRingBuffer<T>
    {
        private readonly T[] _buffer;
        private readonly object _sync = new object();
        private int _head;
        private int _count;

        /// <summary>Gets the maximum number of items retained before oldest entries are overwritten.</summary>
        public int Capacity => _buffer.Length;

        /// <summary>Gets the current number of stored items (0 to <see cref="Capacity"/>).</summary>
        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _count;
                }
            }
        }

        /// <summary>
        /// Initializes a fixed-capacity ring buffer.
        /// </summary>
        public NetSimRingBuffer(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
            }

            _buffer = new T[capacity];
        }

        /// <summary>
        /// Appends <paramref name="item"/> to the buffer, overwriting the oldest item when full.
        /// </summary>
        public void Push(T item)
        {
            lock (_sync)
            {
                _buffer[_head] = item;
                _head = (_head + 1) % _buffer.Length;
                if (_count < _buffer.Length)
                {
                    _count++;
                }
            }
        }

        /// <summary>
        /// Attempts to retrieve the most recently pushed item without removing it.
        /// </summary>
        public bool TryGetLatest(out T item)
        {
            lock (_sync)
            {
                if (_count == 0)
                {
                    item = default;
                    return false;
                }

                int latestIndex = (_head - 1 + _buffer.Length) % _buffer.Length;
                item = _buffer[latestIndex];
                return true;
            }
        }

        /// <summary>
        /// Clears <paramref name="destination"/> and copies all stored items in chronological (oldest-to-newest) order.
        /// </summary>
        public void CopyTo(List<T> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            lock (_sync)
            {
                if (_count == 0)
                {
                    return;
                }

                if (destination.Capacity < _count)
                {
                    destination.Capacity = _count;
                }

                int start = (_head - _count + _buffer.Length) % _buffer.Length;
                for (int i = 0; i < _count; i++)
                {
                    destination.Add(_buffer[(start + i) % _buffer.Length]);
                }
            }
        }

        /// <summary>
        /// Allocates and returns a snapshot array of all stored items in chronological (oldest-to-newest) order.
        /// </summary>
        public T[] ToArray()
        {
            lock (_sync)
            {
                var result = new T[_count];
                if (_count == 0)
                {
                    return result;
                }

                int start = (_head - _count + _buffer.Length) % _buffer.Length;
                for (int i = 0; i < _count; i++)
                {
                    result[i] = _buffer[(start + i) % _buffer.Length];
                }

                return result;
            }
        }

        /// <summary>
        /// Removes all stored items and resets internal head and count indices.
        /// </summary>
        public void Clear()
        {
            lock (_sync)
            {
                Array.Clear(_buffer, 0, _buffer.Length);
                _head = 0;
                _count = 0;
            }
        }
    }
}
