#if !MOCK_PAYMENTS
using System;
using System.Linq;
using AtS.GGintegration.Interaction;
using AtS.GGintegration.ws_client;

internal static partial class Program
{
    static void QueueLimits()
    {
        int warnings = 0;
        var queue = new CommandQueue(_ => warnings++);
        GameCommand Item(int id) => new(GameAction.GiftGold, id.ToString());
        for (int i = 0; i < 1026; i++) queue.Enqueue(Item(i));
        Check(warnings == 1, "queue full warns once per overflow burst");
        var ids = new System.Collections.Generic.List<long?>();
        void Record(GameCommand cmd) => ids.Add(long.Parse(cmd.UserName));
        queue.Drain(() => false, Record);
        Check(ids.Count == 0, "full queue cannot override time lock");
        queue.Drain(() => true, Record);
        Check(ids.Count == 16, "bounded drain after prolonged time lock");
        for (int i = 0; i < 17; i++) queue.Enqueue(Item(1026 + i));
        Check(warnings == 2, "new overflow warns again after space opens");
        for (int i = 0; i < 65; i++) queue.Drain(() => true, Record);
        Check(ids.SequenceEqual(Enumerable.Range(0, 1024).Concat(Enumerable.Range(1026, 16)).Select(i => (long?)i)),
            "retain oldest 1024 and admit new commands once space opens");
        queue.Enqueue(Item(1));
        queue.Enqueue(Item(2));
        queue.Drain(() => true, cmd => { Record(cmd); queue.Close(); });
        queue.Enqueue(Item(3));
        queue.Drain(() => true, Record);
        Check(ids.Count == 1041 && ids.Last() == 1, "close during execution discards backlog and rejects late callbacks");

        var concurrent = new CommandQueue(_ => throw new InvalidOperationException());
        int consumer = Environment.CurrentManagedThreadId;
        ids.Clear();
        concurrent.Enqueue(Item(1));
        concurrent.Drain(() => true, cmd =>
        {
            if (Environment.CurrentManagedThreadId != consumer) throw new InvalidOperationException();
            Record(cmd);
            if (ids.Count == 1 && !System.Threading.Tasks.Task.Run(() => concurrent.Enqueue(Item(2))).Wait(2000))
                throw new TimeoutException("producer blocked by game action");
        });
        Check(ids.SequenceEqual(new long?[] { 1, 2 }), "network can enqueue during an action; only consumer executes FIFO");
    }
}
#endif
