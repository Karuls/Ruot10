using Shared;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Server;

public class Event
{
    public string EventType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public DateTime Timestamp { get; set; } = DateTime.Now;
}

public interface ISubscriber
{
    string Name { get; }
    void Handle(Event ev);
}

public class Broker
{
    public string Name { get; }
    private readonly Dictionary<string, List<ISubscriber>> _subs = new();
    private readonly object _lock = new();

    
    private readonly Queue<Event> _eventQueue = new();

    
    private readonly List<Event> _retryQueue = new();

    public Broker(string name) { Name = name; }

    public void Subscribe(string type, ISubscriber sub)
    {
        lock (_lock)
        {
            if (!_subs.ContainsKey(type)) _subs[type] = new List<ISubscriber>();
            _subs[type].Add(sub);
            
            Console.WriteLine($"[{Name}] {sub.Name} подписан на {type}");
        }
    }
    public void Publish(Event ev)
    {
        Console.WriteLine($"[{ev.Timestamp:HH:mm:ss.fff}] Publisher → PUBLISH {ev.EventType} в {Name}");
        lock (_lock) { _eventQueue.Enqueue(ev); }
        ProcessQueue();
    }

    private void ProcessQueue()
    {
        lock (_lock)
        {
            while (_eventQueue.Count > 0)
            {
                var ev = _eventQueue.Dequeue();
                if (!_subs.ContainsKey(ev.EventType)) continue;

                foreach (var sub in _subs[ev.EventType])
                {
                    Task.Run(() => DeliverWithRetry(ev, sub));
                }
            }
        }
    }

    private void DeliverWithRetry(Event ev, ISubscriber sub)
    {
        int maxAttempts = 3;
        for (int i = 1; i <= maxAttempts; i++)
        {
            try
            {
                sub.Handle(ev);
                return; 
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{Name}] Попытка {i}/3 доставки {sub.Name} провалилась: {ex.Message}");
                if (i == maxAttempts)
                {
                    Console.WriteLine($"[{Name}] Событие {ev.EventType} отправлено в RetryQueue для {sub.Name}.");
                    lock (_lock) { _retryQueue.Add(ev); } 
                }
                Thread.Sleep(500);
            }
        }
    }

   
    public void ResendRetryQueue()
    {
        lock (_lock)
        {
            if (_retryQueue.Count == 0) return;

            Console.WriteLine($"[{Name}] Починка подписчика! Отправляем застрявшие события из RetryQueue: {_retryQueue.Count} шт.");
            foreach (var ev in _retryQueue)
            {
                _eventQueue.Enqueue(ev); 
            }
            _retryQueue.Clear();
        }
        ProcessQueue(); 
    }
}

public class LoggerSub : ISubscriber
{
    public string Name => "Logger";
    public void Handle(Event ev) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Logger → SUCCESS: {ev.EventType} {ev.EntityId}");
}

public class FloristSub : ISubscriber
{
    public string Name => "FloristService";
    public bool IsAvailable = true;

    public void Handle(Event ev)
    {
        if (!IsAvailable) throw new Exception("Сервис недоступен"); 
        Thread.Sleep(2000);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] FloristService → SUCCESS: назначен флорист на {ev.EntityId}");
    }
}

public class NotifierSub : ISubscriber
{
    public string Name => "NotificationService";
    public void Handle(Event ev)
    {
        Thread.Sleep(1000);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] NotificationService → SUCCESS: СМС отправлено для {ev.EntityId}");
    }
}

public class AnalyticsSub : ISubscriber
{
    public string Name => "AnalyticsService";
    public void Handle(Event ev) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Analytics → Учет события: {ev.EventType}");
}


public class DeliveryServiceSub : ISubscriber
{
    public string Name => "DeliveryService";
    public void Handle(Event ev) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] DeliveryService → Принял событие: {ev.EventType} для {ev.EntityId}");
}