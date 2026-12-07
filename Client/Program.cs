using System.Net.Sockets;
using Shared;

TcpClient client;
NetworkStream stream;

TimeSpan clockOffset = TimeSpan.FromSeconds(5);
TimeSpan timeCorrection = TimeSpan.Zero;

DateTime ClientLocalTime() => DateTime.UtcNow + clockOffset;
DateTime ClientSyncedTime() => DateTime.UtcNow + clockOffset + timeCorrection;

try
{
    client = new TcpClient();
    client.Connect("127.0.0.1", Protocol.Port);
    stream = client.GetStream();
    Console.WriteLine("Подключено к серверу.\n");
}
catch (Exception ex)
{
    Console.WriteLine("Сервер недоступен: " + ex.Message);
    return;
}

while (true)
{
    Console.WriteLine();
    Console.WriteLine("════════════ МЕНЮ ════════════");
    Console.WriteLine("1 — Создать заказ");
    Console.WriteLine("2 — Кастомизировать букет");
    Console.WriteLine("3 — Назначить флориста");
    Console.WriteLine("4 — Организовать доставку");
    Console.WriteLine("5 - Синхронизация времени");
    Console.WriteLine("6 - Показать заказы (из БД)");
    Console.WriteLine("7 - Эксперимент БЕЗ транзакции (с ошибкой)");
    Console.WriteLine("8 - Эксперимент С транзакцией (с ошибкой)");
    Console.WriteLine("9 - Зарегистрировать нового клиента");
    Console.WriteLine("10 - Имитировать отказ Primary (Failover)");
    Console.WriteLine("11 - Восстановить Primary (Recovery)");
    Console.WriteLine("12 - Сломать/Починить FloristService");
    Console.WriteLine("13 - Консенсус: Выбрать лидера");
    Console.WriteLine("14 - Консенсус: Сломать лидера");
    Console.WriteLine("15 - Консенсус: Предложить значение (Голосование)");
    Console.WriteLine("16 - Консенсус: Сломать Node 5");
    Console.WriteLine("17 - Консенсус: Починить Node 5");
    Console.WriteLine("18 - Консенсус: Проверить Heartbeat (Пульс)");

    Console.WriteLine("0 — Выход");
    Console.Write("> ");
    var op = Console.ReadLine();
    if (op == "0") break;

    var req = new Request();

    switch (op)
    { 
        case "1":
            Console.WriteLine();
            Console.WriteLine("─── Создать заказ ───");
            Console.WriteLine();

            req.Operation = "ShowBouquets";
            Protocol.WriteLine(stream, Protocol.Serialize(req));
            var line0 = Protocol.ReadLine(stream);
            var resp0 = Protocol.Deserialize<Response>(line0);
            if (resp0 != null && resp0.Success) Console.WriteLine(resp0.Data);

            
            Console.WriteLine();
            req = new Request { Operation = "CreateOrder" };
            Console.Write("Номер заказа: "); req.Args["customerId"] = Console.ReadLine() ?? "";
            Console.Write("букет: "); req.Args["bouquetId"] = Console.ReadLine() ?? "";
            Console.Write("количество: "); req.Args["quantity"] = Console.ReadLine() ?? "";
            Console.Write("адрес: "); req.Args["address"] = Console.ReadLine() ?? "";


            break;

        case "2":
            Console.WriteLine();
            Console.WriteLine("─── Кастомизировать букет ───");
            Console.WriteLine();
            Console.WriteLine("Доступные букеты:");

            req.Operation = "ShowBouquets";
            Protocol.WriteLine(stream, Protocol.Serialize(req));
            var line1 = Protocol.ReadLine(stream);
            var resp1 = Protocol.Deserialize<Response>(line1);
            if (resp1 != null && resp1.Success) Console.WriteLine(resp1.Data);

            Console.WriteLine();
            req = new Request { Operation = "CustomizeBouquet" };
            Console.Write("букет: "); req.Args["bouquetId"] = Console.ReadLine() ?? "";
            Console.Write("цветок: "); req.Args["addFlower"] = Console.ReadLine() ?? "";
            Console.Write("количество: "); req.Args["quantity"] = Console.ReadLine() ?? "";
            break;

        case "3":
            Console.WriteLine();
            Console.WriteLine("─── Назначить флориста ───");
            Console.WriteLine();
            Console.WriteLine("Флористы: 1 - Анна, 2 - Пётр");
            req = new Request { Operation = "AssignFlorist" };
            Console.Write("заказ: "); req.Args["orderId"] = Console.ReadLine() ?? "";
            Console.Write("флорист (1 или 2): "); req.Args["floristId"] = Console.ReadLine() ?? "";
            break;

        case "4":
            Console.WriteLine();
            Console.WriteLine("─── Организовать доставку ───");
            Console.WriteLine();
            req = new Request { Operation = "ArrangeDelivery" };
            Console.Write("заказ: "); req.Args["orderId"] = Console.ReadLine() ?? "";
            Console.Write("время: "); req.Args["time"] = Console.ReadLine() ?? "";
            break;

        case "5":
            Console.WriteLine();
            Console.WriteLine("─── Синхронизация времени ───");
            Console.WriteLine();

            var localBefore = ClientLocalTime();
            Console.WriteLine($"Локальное время клиента:  {localBefore:HH:mm:ss.fff}");
            Console.WriteLine($"Смещение часов клиента:   {clockOffset.TotalSeconds:+0;-0} сек");
            Console.WriteLine();

            var requestTime = DateTime.UtcNow;

            req = new Request { Operation = "TIME_REQUEST" };
            Protocol.WriteLine(stream, Protocol.Serialize(req));
            var timeLine = Protocol.ReadLine(stream);
            var timeResp = Protocol.Deserialize<Response>(timeLine);

            var responseTime = DateTime.UtcNow;
            var rtt = responseTime - requestTime;

            if (timeResp == null || !timeResp.Success || string.IsNullOrEmpty(timeResp.Data))
            {
                Console.WriteLine("ОШИБКА: не удалось получить время сервера");
                break;
            }

            var serverTime = DateTime.Parse(timeResp.Data, null, System.Globalization.DateTimeStyles.RoundtripKind);
            var halfRtt = rtt / 2;
            var localEquivalent = requestTime + halfRtt + clockOffset;
            timeCorrection = serverTime - localEquivalent;

            Console.WriteLine($"Request time (UTC):       {requestTime:HH:mm:ss.fff}");
            Console.WriteLine($"Response time (UTC):      {responseTime:HH:mm:ss.fff}");
            Console.WriteLine($"RTT:                      {rtt.TotalMilliseconds:0} мс");
            Console.WriteLine($"Оценка задержки (RTT/2):  {halfRtt.TotalMilliseconds:0} мс");
            Console.WriteLine($"Время сервера:            {serverTime:HH:mm:ss.fff}");
            Console.WriteLine($"Поправка:                 {timeCorrection.TotalSeconds:+0.000;-0.000} сек");
            Console.WriteLine();
            Console.WriteLine($"Скорректированное время:  {ClientSyncedTime():HH:mm:ss.fff}");
            break;

        case "6":
            req = new Request { Operation = "ShowOrders" };
            break;

        case "7":
            req = new Request { Operation = "SimulateNoTransaction" };
            break;
        case "8":
            req = new Request { Operation = "SimulateTransaction" };
            break;
        case "9":
            Console.WriteLine();
            Console.WriteLine("─── Новый клиент ───");
            req = new Request { Operation = "CreateCustomer" };
            Console.Write("Имя: "); req.Args["name"] = Console.ReadLine() ?? "";
            Console.Write("Телефон: "); req.Args["phone"] = Console.ReadLine() ?? "";
            break;
        case "10":
            req = new Request { Operation = "FailPrimary" };
            break;
        case "11":
            req = new Request { Operation = "RecoverPrimary" };
            break;
        case "12":
            req = new Request { Operation = "ToggleFloristSub" };
            break;
        case "13":
            req = new Request { Operation = "Consensus_Elect" };
            break;
        case "14":
            req = new Request { Operation = "Consensus_Fail" };
            break;
        case "15":
            Console.WriteLine();
            Console.WriteLine("─── Голосование (Консенсус) ───");
            Console.WriteLine("Сколько узлов доступно? Введите их голоса (например: Y,Y,N,Y).");
            Console.WriteLine("Y - согласен, N - отказ.");
            Console.Write("Голоса: ");
            string votesInput = Console.ReadLine() ?? "Y,Y,Y";

            req = new Request { Operation = "Consensus_Propose" };
            req.Args["votes"] = votesInput;
            break;
        case "16": req = new Request { Operation = "Node_Fail5" }; break;     // Сломать 5-й
        case "17": req = new Request { Operation = "Node_Recover5" }; break;  // Восстановить 5-й
        case "18": req = new Request { Operation = "Consensus_Check" }; break; // Проверить пульс

        default:
            req.Operation = "Unknown";
            break;
    }

    try
    {
        Protocol.WriteLine(stream, Protocol.Serialize(req));
        var line = Protocol.ReadLine(stream);
        if (string.IsNullOrEmpty(line))
        {
            Console.WriteLine("\n[СЕТЕВАЯ ОШИБКА]: Сервер отключился (пустой ответ).");
            break; 
        }
        var resp = Protocol.Deserialize<Response>(line);

        if (resp == null) Console.WriteLine("Пустой ответ");
        else if (resp.Success) Console.WriteLine("\nOK: " + resp.Data);
        else Console.WriteLine("\nОШИБКА: " + resp.Error);
    }
    catch (System.IO.IOException)
    {
        Console.WriteLine("\n[СЕТЕВАЯ ОШИБКА]: Соединение с сервером разорвано (Контейнер остановлен).");
        break; 
    }
    catch (System.Net.Sockets.SocketException)
    {
        Console.WriteLine("\n[СЕТЕВАЯ ОШИБКА]: Сервер недоступен. Проверьте, запущен ли контейнер.");
        break;
    }
    catch (Exception ex)
    {
        Console.WriteLine("\n[НЕИЗВЕСТНАЯ ОШИБКА]: " + ex.Message);
        break;
    }
}

client.Close();