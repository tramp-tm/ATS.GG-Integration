using System;
using System.Collections.Generic;
using AtS.GGintegration.Interaction;

namespace AtS.GGintegration.ws_client;

// One network producer, one Unity consumer. Never call game code under the lock.
internal sealed class CommandQueue(Action<string> warn)
{
    private const int _capacity = 1024;
    private const int _frameBudget = 16;
    private readonly Queue<GameCommand> _pending = new();
    private bool _closed;
    private bool _overflow;

    public int Count { get { lock (_pending) return _pending.Count; } }

    public bool Enqueue(GameCommand command)
    {
        lock (_pending)
        {
            if (_closed) return false;
            if (_pending.Count < _capacity)
            {
                _pending.Enqueue(command);
                return true;
            }
            if (_overflow) return false;
            _overflow = true;
        }
        warn($"GoodGame command queue full ({_capacity}). Rejecting new commands until space is available.");
        return false;
    }

    // Drain and Close run only on the main thread. A command can itself close the session.
    public void Drain(Func<bool> canExecute, Action<GameCommand> execute)
    {
        for (int i = 0; i < _frameBudget; i++)
        {
            lock (_pending)
            {
                if (_pending.Count == 0) return;
            }
            if (!canExecute()) return;
            GameCommand command;
            lock (_pending)
            {
                if (_closed) return;
                command = _pending.Dequeue();
                _overflow = false;
            }
            execute(command);
        }
    }

    public void Close()
    {
        lock (_pending)
        {
            _closed = true;
            _pending.Clear();
        }
    }
}
