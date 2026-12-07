using System.Net;
using System.Net.Sockets;
using Shared;

var bouquets = new List<Bouquet>
{
    new() { Id = 1, Name = "Розы 15шт",     Price = 2500, Stock = 1, Recipe = new(StringComparer.OrdinalIgnoreCase) { ["Роза"] = 15 } },
    new() { Id = 2, Name = "Тюльпаны 25шт", Price = 1800, Stock = 5, Recipe = new(StringComparer.OrdinalIgnoreCase) { ["Тюльпан"] = 25 } },
    new() { Id = 3, Name = "Микс весенний", Price = 3200, Stock = 3, Recipe = new(StringComparer.OrdinalIgnoreCase) { ["Роза"] = 5, ["Тюльпан"] = 5, ["Ирис"] = 5 } },
};

var florists = new List<Florist>
{
    new() { Id = 1, Name = "Анна", Busy = false },
    new() { Id = 2, Name = "Пётр", Busy = false },
};

var orders = new List<Order>();
int nextOrderId = 1;

var flowerStock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
{
    ["Роза"] = 200,
    ["Тюльпан"] = 150,
    ["Ирис"] = 100,
};

int clientCounter = 0;
var sem = new SemaphoreSlim(1, 1);

// ---- запуск ----
var listener = new TcpListener(IPAddress.Loopback, Protocol.Port);
listener.Start();
Console.WriteLine($"[{Now()}] [SERVER] Порт {Protocol.Port}. Жду клиентов...");

while (true)
{
    var tcpClient = listener.AcceptTcpClient();
    int clientId = Interlocked.Increment(ref clientCounter);

    Console.WriteLine($"[{Now()}] Client {clientId} → ПОДКЛЮЧИЛСЯ");

    _ = Task.Run(() => Handle(tcpClient, clientId));
}

// ---- обработка клиента ----
async Task Handle(TcpClient tcpClient, int clientId)   
{
    try
    {
        using var stream = tcpClient.GetStream();
        while (true)
        {
            var line = Protocol.ReadLine(stream);
            if (string.IsNullOrEmpty(line)) break;

            Console.WriteLine($"[{Now()}] Client {clientId} → ЗАПРОС: {line}");

            Response resp;
            try
            {
                var req = Protocol.Deserialize<Request>(line);
                if (req == null) resp = Response.Fail("Пустой запрос");
                else
                {
                    Console.WriteLine($"[{Now()}] Client {clientId} → START '{req.Operation}', TaskId={Task.CurrentId}");
                    resp = await HandleRequest(req, clientId);   
                    Console.WriteLine($"[{Now()}] Client {clientId} → END   '{req.Operation}'");
                }
            }
            catch (Exception ex)
            {
                resp = Response.Fail("Ошибка обработки: " + ex.Message);
            }

            var json = Protocol.Serialize(resp);
            Protocol.WriteLine(stream, json);
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[{Now()}] Client {clientId} → ОШИБКА: {ex.Message}");
    }
    finally
    {
        tcpClient.Close();
        Console.WriteLine($"[{Now()}] Client {clientId} → ОТКЛЮЧИЛСЯ");
    }
}


async Task<Response> HandleRequest(Request req, int clientId)   
{
    return req.Operation switch
    {
        "CreateOrder" => await CreateOrder(req.Args, clientId),
        "CustomizeBouquet" => CustomizeBouquet(req.Args),
        "AssignFlorist" => AssignFlorist(req.Args),
        "ArrangeDelivery" => ArrangeDelivery(req.Args),
        "ShowBouquets" => ShowBouquets(),
        "ShowFlowers" => ShowFlowers(),
        "ShowFlorists" => ShowFlorists(),
        "TIME_REQUEST" => TimeRequest(clientId),
        _ => Response.Fail($"Неизвестная операция: {req.Operation}")
    };
}

async Task<Response> CreateOrder(Dictionary<string, string> a, int clientId)  
{
    if (!int.TryParse(a.GetValueOrDefault("customerId"), out var cid) || cid <= 0)
        return Response.Fail("Некорректный customerId");
    if (!int.TryParse(a.GetValueOrDefault("bouquetId"), out var bid))
        return Response.Fail("Некорректный bouquetId");
    if (!int.TryParse(a.GetValueOrDefault("quantity"), out var qty) || qty <= 0)
        return Response.Fail("Некорректное quantity");

    var b = bouquets.FirstOrDefault(x => x.Id == bid);
    if (b == null) return Response.Fail($"Букет {bid} не найден");

    Console.WriteLine($"[{Now()}] Client {clientId} → WAIT (SemaphoreSlim)");
    await sem.WaitAsync();
    try
    {
        Console.WriteLine($"[{Now()}] Client {clientId} → ENTERED");
        Console.WriteLine($"[{Now()}] Client {clientId} → ПРОВЕРЯЕТ: Stock={b.Stock}, просит {qty}");

        
        await Task.Delay(3000);

        if (b.Stock < qty)
        {
            Console.WriteLine($"[{Now()}] Client {clientId} → FAIL: Stock={b.Stock} < qty={qty}");
            return Response.Fail($"Мало на складе: {b.Stock}");
        }

        b.Stock -= qty;
        b.Ordered += qty;

        Console.WriteLine($"[{Now()}] Client {clientId} → SUCCESS: Stock после = {b.Stock}");

        var o = new Order
        {
            Id = nextOrderId++,
            CustomerId = cid,
            BouquetId = bid,
            Quantity = qty,
            Address = a.GetValueOrDefault("address", "-"),
            Status = "Created"
        };
        orders.Add(o);

        return Response.Ok($"Заказ #{o.Id} создан. Букет \"{b.Name}\", {qty} шт. Остаток: {b.Stock}");
    }
    finally
    {
        
        Console.WriteLine($"[{Now()}] Client {clientId} → RELEASE (Semaphore)");
        sem.Release();
    }
}

Response CustomizeBouquet(Dictionary<string, string> a)
{
    if (!int.TryParse(a.GetValueOrDefault("bouquetId"), out var bid))
        return Response.Fail("Некорректный bouquetId");
    var b = bouquets.FirstOrDefault(x => x.Id == bid);
    if (b == null) return Response.Fail($"Букет {bid} не найден");

    var add = a.GetValueOrDefault("addFlower", "").Trim();
    if (add == "") return Response.Fail("Укажите addFlower");

    if (!int.TryParse(a.GetValueOrDefault("quantity"), out var qty) || qty <= 0)
        return Response.Fail("Некорректное quantity");

    if (!flowerStock.TryGetValue(add, out var available))
        return Response.Fail($"Цветок {add} отсутствует на складе");

    if (available < qty)
        return Response.Fail($"На складе мало {add}: есть {available}, просите {qty}");

    flowerStock[add] -= qty;

    if (b.Extra.ContainsKey(add)) b.Extra[add] += qty;
    else b.Extra[add] = qty;

    var рецепт = string.Join(", ", b.Recipe.Select(kv => $"{kv.Key} x{kv.Value}"));
    var досыпано = string.Join(", ", b.Extra.Select(kv => $"{kv.Key} x{kv.Value}"));
    return Response.Ok($"Букет \"{b.Name}\": рецепт {рецепт}, досыпано {досыпано}. Остаток цветов: {add} = {flowerStock[add]}");
}

Response AssignFlorist(Dictionary<string, string> a)
{
    if (!int.TryParse(a.GetValueOrDefault("orderId"), out var oid))
        return Response.Fail("Некорректный orderId");
    if (!int.TryParse(a.GetValueOrDefault("floristId"), out var fid))
        return Response.Fail("Некорректный floristId");

    var o = orders.FirstOrDefault(x => x.Id == oid);
    if (o == null) return Response.Fail($"Заказ {oid} не найден");

    var f = florists.FirstOrDefault(x => x.Id == fid);
    if (f == null) return Response.Fail($"Флорист {fid} не найден");
    if (f.Busy) return Response.Fail($"Флорист {f.Name} занят");

    if (o.FloristId is int старыйId && старыйId != fid)
    {
        var старый = florists.FirstOrDefault(x => x.Id == старыйId);
        if (старый != null) старый.Busy = false;
    }

    f.Busy = true;
    o.FloristId = fid;
    o.Status = "FloristAssigned";

    return Response.Ok($"Заказ #{o.Id}: назначен {f.Name}");
}

Response ArrangeDelivery(Dictionary<string, string> a)
{
    if (!int.TryParse(a.GetValueOrDefault("orderId"), out var oid))
        return Response.Fail("Некорректный orderId");

    var o = orders.FirstOrDefault(x => x.Id == oid);
    if (o == null) return Response.Fail($"Заказ {oid} не найден");
    if (o.FloristId == null) return Response.Fail("Сначала назначьте флориста");

    var t = a.GetValueOrDefault("time", "").Trim();
    if (t == "") return Response.Fail("Укажите time");

    o.DeliveryTime = t;
    o.Status = "DeliveryArranged";

    if (o.FloristId is int fid)
    {
        var f = florists.FirstOrDefault(x => x.Id == fid);
        if (f != null) f.Busy = false;
    }

    return Response.Ok($"Заказ #{o.Id}: доставка на {t}");
}


Response TimeRequest(int clientId)
{
    var serverTime = DateTime.UtcNow;
    Thread.Sleep(1500);  
    Console.WriteLine($"[{Now()}] Client {clientId} → TIME_REQUEST → serverTime={serverTime:HH:mm:ss.fff}");
    return Response.Ok(serverTime.ToString("o"));
}


Response ShowBouquets()
{
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("Доступные букеты:");
    foreach (var b in bouquets)
    {
        var состав = string.Join(", ", b.Recipe.Select(kv => $"{kv.Key} x{kv.Value}"));
        sb.AppendLine($"  {b.Id}) \"{b.Name}\" — на складе {b.Stock} шт, цена {b.Price}, состав: {состав}");
    }
    return Response.Ok(sb.ToString());
}

Response ShowFlowers()
{
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("Цветы на складе:");
    foreach (var kv in flowerStock)
        sb.AppendLine($"  {kv.Key} = {kv.Value}");
    return Response.Ok(sb.ToString());
}

Response ShowFlorists()
{
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("Флористы:");
    foreach (var f in florists)
    {
        var статус = f.Busy ? $"занят (заказ #{orders.FirstOrDefault(o => o.FloristId == f.Id)?.Id})" : "свободен";
        sb.AppendLine($"  {f.Id}) {f.Name} — {статус}");
    }
    return Response.Ok(sb.ToString());
}

static string Now() => DateTime.Now.ToString("HH:mm:ss.fff");

