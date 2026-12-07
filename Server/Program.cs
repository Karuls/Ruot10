using Microsoft.Data.Sqlite;
using Server;
using Shared;
using System.Net;
using System.Net.Sockets;

string appMode = Environment.GetEnvironmentVariable("APP_MODE") ?? "default";
Console.WriteLine($"[CONFIG] Application mode: {appMode}");

int clientCounter = 0;
var consensusSys = new ConsensusManager();
var brokerOrders = new Broker("Broker_Заказы");
var brokerDelivery = new Broker("Broker_Доставка");

var logger = new LoggerSub();
var floristSub = new FloristSub();
var notifier = new NotifierSub();
var analytics = new AnalyticsSub();
var deliveryService = new DeliveryServiceSub();


brokerOrders.Subscribe("OrderCreated", logger);
brokerOrders.Subscribe("OrderCreated", floristSub);
brokerOrders.Subscribe("OrderCreated", notifier);
brokerOrders.Subscribe("OrderCreated", analytics);


brokerDelivery.Subscribe("BouquetPrepared", logger);
brokerDelivery.Subscribe("BouquetPrepared", deliveryService);
brokerDelivery.Subscribe("DeliveryArranged", logger);
bool isPrimaryFailed = false; 
string activeDb = "primary.db";
string dbPath = Environment.GetEnvironmentVariable("DB_PATH") ?? "primary.db";
string replicaDbPath = Environment.GetEnvironmentVariable("REPLICA_DB_PATH") ?? "replica.db";
object lockObject = new object();



InitDatabase();

var listener = new TcpListener(IPAddress.Any, Protocol.Port);
listener.Start();
Console.WriteLine($"[{Now()}] [SERVER] Порт {Protocol.Port}. Жду клиентов...");

while (true)
{
    var tcpClient = listener.AcceptTcpClient();
    int clientId = Interlocked.Increment(ref clientCounter);
    Console.WriteLine($"[{Now()}] Client {clientId} → ПОДКЛЮЧИЛСЯ");
    _ = Task.Run(() => Handle(tcpClient, clientId));
}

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
                    Console.WriteLine($"[{Now()}] Client {clientId} → START '{req.Operation}'");
                    resp = await HandleRequest(req, clientId);
                    Console.WriteLine($"[{Now()}] Client {clientId} → END   '{req.Operation}'");
                }
            }
            catch (Exception ex)
            {
                resp = Response.Fail("Ошибка обработки: " + ex.Message);
            }

            Protocol.WriteLine(stream, Protocol.Serialize(resp));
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
        "CreateCustomer" => CreateCustomer(req.Args),
        "ShowOrders" => ShowOrders(),
        "SimulateNoTransaction" => SimulateNoTransaction(req.Args, clientId),
        "SimulateTransaction" => SimulateTransaction(req.Args, clientId),
        "FailPrimary" => FailPrimary(clientId),
        "RecoverPrimary" => RecoverPrimary(),
        "ToggleFloristSub" => ToggleFloristSub(),
        "Consensus_Elect" => HandleConsensusElect(),
        "Consensus_Fail" => HandleConsensusFail(),
        "Consensus_Propose" => HandleConsensusPropose(req.Args),
        "Node_Fail5" => HandleNodeFail(5),
        "Node_Recover5" => HandleNodeRecover(5),
        "Consensus_Check" => HandleConsensusCheck(),
        _ => Response.Fail($"Неизвестная операция: {req.Operation}")
    };
}



async Task<Response> CreateOrder(Dictionary<string, string> a, int clientId)
{
    if (!int.TryParse(a.GetValueOrDefault("customerId"), out var cid))
        return Response.Fail("Некорректный customerId");
    if (!int.TryParse(a.GetValueOrDefault("bouquetId"), out var bid))
        return Response.Fail("Некорректный bouquetId");
    if (!int.TryParse(a.GetValueOrDefault("quantity"), out var qty) || qty <= 0)
        return Response.Fail("Некорректное quantity");

    Console.WriteLine($"[{Now()}] Client {clientId} → LOCK (ожидание)");

    lock (lockObject)
    {
        Console.WriteLine($"[{Now()}] Client {clientId} → ВОШЁЛ В LOCK");

        string dbFile = isPrimaryFailed ? replicaDbPath : dbPath;
        using var conn = new SqliteConnection($"Data Source={dbFile}");
        conn.Open();

        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT Stock FROM Bouquets WHERE Id = $id";
        checkCmd.Parameters.AddWithValue("$id", bid);
        var stockObj = checkCmd.ExecuteScalar();

        if (stockObj == null) return Response.Fail("Букет не найден");

        long stock = (long)stockObj;
        Console.WriteLine($"[{Now()}] Client {clientId} → ПРОВЕРКА: Stock = {stock}, просит {qty}");

        if (stock < qty)
        {
            Console.WriteLine($"[{Now()}] Client {clientId} → UNLOCK (мало на складе)");
            return Response.Fail($"Мало на складе: {stock}");
        }

        using var updCmd = conn.CreateCommand();
        updCmd.CommandText = "UPDATE Bouquets SET Stock = Stock - $q WHERE Id = $id";
        updCmd.Parameters.AddWithValue("$q", qty);
        updCmd.Parameters.AddWithValue("$id", bid);
        updCmd.ExecuteNonQuery();

        using var insCmd = conn.CreateCommand();
        insCmd.CommandText = @"INSERT INTO Orders (CustomerId, BouquetId, Quantity, Status) 
                               VALUES ($c, $b, $q, 'Created');
                               SELECT last_insert_rowid();";
        insCmd.Parameters.AddWithValue("$c", cid);
        insCmd.Parameters.AddWithValue("$b", bid);
        insCmd.Parameters.AddWithValue("$q", qty);
        long orderId = (long)insCmd.ExecuteScalar()!;

        
        if (!isPrimaryFailed)
        {
            Console.WriteLine($"[{Now()}] Replication → START");
            ReplicateToReplica("UPDATE Bouquets SET Stock = Stock - $q WHERE Id = $id",
                new() { { "$q", qty }, { "$id", bid } });
            ReplicateToReplica("INSERT INTO Orders (Id, CustomerId, BouquetId, Quantity, Status) VALUES ($id, $c, $b, $q, 'Created')",
                new() { { "$id", orderId }, { "$c", cid }, { "$b", bid }, { "$q", qty } });
        }

        Console.WriteLine($"[{Now()}] Client {clientId} → SUCCESS: Заказ #{orderId}, Stock = {stock - qty}");
        Console.WriteLine($"[{Now()}] Client {clientId} → UNLOCK");


        brokerOrders.Publish(new Event { EventType = "OrderCreated", EntityId = $"Заказ #{orderId}" });

        return Response.Ok($"Заказ #{orderId} создан. Остаток: {stock - qty}");
    }
}
Response CustomizeBouquet(Dictionary<string, string> a)
{
    if (!int.TryParse(a.GetValueOrDefault("bouquetId"), out var bid))
        return Response.Fail("Некорректный bouquetId");
    if (!int.TryParse(a.GetValueOrDefault("quantity"), out var qty) || qty <= 0)
        return Response.Fail("Некорректное quantity");

    var add = a.GetValueOrDefault("addFlower", "").Trim();
    if (add == "") return Response.Fail("Укажите addFlower");

    string dbFile = isPrimaryFailed ? replicaDbPath : dbPath;
    using var conn = new SqliteConnection($"Data Source={dbFile}");
    conn.Open();

    using var cmd = conn.CreateCommand();
    cmd.CommandText = "UPDATE Bouquets SET Recipe = Recipe || $add WHERE Id = $id";
    cmd.Parameters.AddWithValue("$add", $",{add}:{qty}");
    cmd.Parameters.AddWithValue("$id", bid);
    int rows = cmd.ExecuteNonQuery();
    if (rows == 0) return Response.Fail("Букет не найден");
    return Response.Ok($"Букет {bid} кастомизирован. Добавлено: {add} x{qty}");
}
Response AssignFlorist(Dictionary<string, string> a)
{
    if (!int.TryParse(a.GetValueOrDefault("orderId"), out var oid))
        return Response.Fail("Некорректный orderId");
    if (!int.TryParse(a.GetValueOrDefault("floristId"), out var fid))
        return Response.Fail("Некорректный floristId");

    string dbFile = isPrimaryFailed ? replicaDbPath : dbPath;
    using var conn = new SqliteConnection($"Data Source={dbFile}");
    conn.Open();

    using var check = conn.CreateCommand();
    check.CommandText = "SELECT Busy FROM Florists WHERE Id = $id";
    check.Parameters.AddWithValue("$id", fid);
    var busyObj = check.ExecuteScalar();

    if (busyObj == null) return Response.Fail("Флорист не найден");
    if ((long)busyObj == 1) return Response.Fail("Флорист занят");

    using var updF = conn.CreateCommand();
    updF.CommandText = "UPDATE Florists SET Busy = 1 WHERE Id = $id";
    updF.Parameters.AddWithValue("$id", fid);
    updF.ExecuteNonQuery();

    using var updD = conn.CreateCommand();
    updD.CommandText = "INSERT INTO Deliveries (OrderId, Address, FloristId) VALUES ($oid, 'Не указан', $fid)";
    updD.Parameters.AddWithValue("$oid", oid);
    updD.Parameters.AddWithValue("$fid", fid);
    updD.ExecuteNonQuery();

    using var updO = conn.CreateCommand();
    updO.CommandText = "UPDATE Orders SET Status = 'FloristAssigned' WHERE Id = $oid";
    updO.Parameters.AddWithValue("$oid", oid);
    updO.ExecuteNonQuery();

    
    if (!isPrimaryFailed)
    {
        ReplicateToReplica("UPDATE Florists SET Busy = 1 WHERE Id = $id", new() { { "$id", fid } });
        ReplicateToReplica("INSERT INTO Deliveries (OrderId, Address, FloristId) VALUES ($oid, 'Не указан', $fid)", new() { { "$oid", oid }, { "$fid", fid } });
        ReplicateToReplica("UPDATE Orders SET Status = 'FloristAssigned' WHERE Id = $oid", new() { { "$oid", oid } });
    }
    
    brokerDelivery.Publish(new Event { EventType = "BouquetPrepared", EntityId = $"Заказ #{oid}" });
    return Response.Ok($"Заказ #{oid}: назначен флорист");
}

Response ArrangeDelivery(Dictionary<string, string> a)
{
    if (!int.TryParse(a.GetValueOrDefault("orderId"), out var oid))
        return Response.Fail("Некорректный orderId");

    var t = a.GetValueOrDefault("time", "").Trim();
    if (t == "") return Response.Fail("Укажите time");

    string dbFile = isPrimaryFailed ? replicaDbPath : dbPath;
    using var conn = new SqliteConnection($"Data Source={dbFile}");
    conn.Open();

    using var cmd = conn.CreateCommand();
    cmd.CommandText = "UPDATE Deliveries SET DeliveryTime = $t WHERE OrderId = $oid";
    cmd.Parameters.AddWithValue("$t", t);
    cmd.Parameters.AddWithValue("$oid", oid);

    int rows = cmd.ExecuteNonQuery();
    if (rows == 0) return Response.Fail("Доставка не найдена (сначала назначьте флориста)");

    using var updO = conn.CreateCommand();
    updO.CommandText = "UPDATE Orders SET Status = 'DeliveryArranged' WHERE Id = $oid";
    updO.Parameters.AddWithValue("$oid", oid);
    updO.ExecuteNonQuery();

    
    if (!isPrimaryFailed)
    {
        ReplicateToReplica("UPDATE Deliveries SET DeliveryTime = $t WHERE OrderId = $oid", new() { { "$t", t }, { "$oid", oid } });
        ReplicateToReplica("UPDATE Orders SET Status = 'DeliveryArranged' WHERE Id = $oid", new() { { "$oid", oid } });
    }
    
    brokerDelivery.Publish(new Event { EventType = "DeliveryArranged", EntityId = $"Заказ #{oid}" });
    return Response.Ok($"Заказ #{oid}: доставка на {t}");
}
Response ShowBouquets()
{
    string dbFile = isPrimaryFailed ? replicaDbPath : dbPath;
    using var conn = new SqliteConnection($"Data Source={dbFile}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT Id, Name, Stock, Price, Recipe FROM Bouquets";
    using var reader = cmd.ExecuteReader();

    var sb = new System.Text.StringBuilder();
    sb.AppendLine("Доступные букеты (из БД):");
    while (reader.Read())
        sb.AppendLine($"  {reader.GetInt32(0)}) \"{reader.GetString(1)}\" — на складе {reader.GetInt32(2)} шт, цена {reader.GetDouble(3)}, состав: {reader.GetString(4)}");
    return Response.Ok(sb.ToString());
}
Response ShowOrders()
{
    string dbFile = isPrimaryFailed ? replicaDbPath : dbPath;
    using var conn = new SqliteConnection($"Data Source={dbFile}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = @"
        SELECT o.Id, COALESCE(c.Name, 'Неизвестен'), COALESCE(b.Name, 'Неизвестен'), o.Quantity, o.Status, d.DeliveryTime 
        FROM Orders o
        LEFT JOIN Customers c ON o.CustomerId = c.Id
        LEFT JOIN Bouquets b ON o.BouquetId = b.Id
        LEFT JOIN Deliveries d ON d.OrderId = o.Id
    ";
    using var reader = cmd.ExecuteReader();

    var sb = new System.Text.StringBuilder();
    sb.AppendLine($"Заказы в БД (Экземпляр: {dbFile}):");
    while (reader.Read())
    {
        var timeStr = reader.IsDBNull(5) ? "не назначено" : reader.GetString(5);
        sb.AppendLine($"  Заказ #{reader.GetInt32(0)}: Клиент={reader.GetString(1)}, Букет={reader.GetString(2)}, Кол-во={reader.GetInt32(3)}, Статус={reader.GetString(4)}, Доставка={timeStr}");
    }
    return Response.Ok(sb.ToString());
}

Response SimulateNoTransaction(Dictionary<string, string> a, int clientId)
{
    using var conn = new SqliteConnection("Data Source=flowers.db");
    conn.Open();

    
    using var cmd1 = conn.CreateCommand();
    cmd1.CommandText = "INSERT INTO Orders (CustomerId, BouquetId, Quantity, Status) VALUES (1, 1, 1, 'Без транзакции')";
    cmd1.ExecuteNonQuery();

    Console.WriteLine($"[{Now()}] Client {clientId} → [БЕЗ ТРАНЗАКЦИИ] Заказ создан");
    Console.WriteLine($"[{Now()}] Client {clientId} → [БЕЗ ТРАНЗАКЦИИ] ИСКУССТВЕННАЯ ОШИБКА (Списание не выполнено)!");

    
    return Response.Fail("Ошибка: Заказ создан, но склад не списан (нет транзакции)");
}

Response SimulateTransaction(Dictionary<string, string> a, int clientId)
{
    using var conn = new SqliteConnection("Data Source=flowers.db");
    conn.Open();
    using var tx = conn.BeginTransaction();

    try
    {
        
        using var cmd1 = conn.CreateCommand();
        cmd1.Transaction = tx;
        cmd1.CommandText = "INSERT INTO Orders (CustomerId, BouquetId, Quantity, Status) VALUES (1, 1, 1, 'С транзакцией')";
        cmd1.ExecuteNonQuery();

        Console.WriteLine($"[{Now()}] Client {clientId} → [ТРАНЗАКЦИЯ] Заказ создан");
        Console.WriteLine($"[{Now()}] Client {clientId} → [ТРАНЗАКЦИЯ] ИСКУССТВЕННАЯ ОШИБКА!");

        
        throw new Exception("Ошибка списания");
    }
    catch
    {
        tx.Rollback();
        Console.WriteLine($"[{Now()}] Client {clientId} → [ТРАНЗАКЦИЯ] ROLLBACK ВЫПОЛНЕН");
        return Response.Fail("Ошибка! Сработал ROLLBACK. БД откатилась.");
    }
}
void InitDatabase()
{
    using var primaryConn = new SqliteConnection($"Data Source={dbPath}");
    using var replicaConn = new SqliteConnection($"Data Source={replicaDbPath}");
    primaryConn.Open();
    replicaConn.Open();

    string schema = @"
        CREATE TABLE IF NOT EXISTS Customers (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Phone TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Bouquets (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Price REAL NOT NULL, Stock INTEGER NOT NULL, Recipe TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Florists (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Busy INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS Orders (Id INTEGER PRIMARY KEY AUTOINCREMENT, CustomerId INTEGER NOT NULL, BouquetId INTEGER NOT NULL, Quantity INTEGER NOT NULL, Status TEXT NOT NULL DEFAULT 'Created');
        CREATE TABLE IF NOT EXISTS Deliveries (Id INTEGER PRIMARY KEY AUTOINCREMENT, OrderId INTEGER NOT NULL, Address TEXT NOT NULL, DeliveryTime TEXT, FloristId INTEGER);
    ";

    string seed = @"
        INSERT INTO Customers (Id, Name, Phone) VALUES (1, 'Иван', '+7-999-111-22-33'), (2, 'Мария', '+7-999-444-55-66'), (99, 'Тестовый Клиент', '000'); 
        INSERT INTO Bouquets (Name, Price, Stock, Recipe) VALUES ('Розы 15шт', 2500, 10, 'Роза:15'), ('Тюльпаны 25шт', 1800, 10, 'Тюльпан:25');
        INSERT INTO Florists (Name, Busy) VALUES ('Анна', 0), ('Пётр', 0);
    ";

    
    using (var cmd = primaryConn.CreateCommand()) { cmd.CommandText = schema; cmd.ExecuteNonQuery(); }
    using (var cmd = replicaConn.CreateCommand()) { cmd.CommandText = schema; cmd.ExecuteNonQuery(); }

    
    using (var check = primaryConn.CreateCommand())
    {
        check.CommandText = "SELECT COUNT(*) FROM Bouquets";
        if ((long)check.ExecuteScalar()! == 0)
        {
            using var seedCmd = primaryConn.CreateCommand(); seedCmd.CommandText = seed; seedCmd.ExecuteNonQuery();
            using var seedCmdR = replicaConn.CreateCommand(); seedCmdR.CommandText = seed; seedCmdR.ExecuteNonQuery();
        }
    }
    Console.WriteLine("[DB] Primary (primary.db) и Replica (replica.db) инициализированы.");
}

void ReplicateToReplica(string sql, Dictionary<string, object> parameters)
{
    
    if (isPrimaryFailed) return;

    try
    {
        using var conn = new SqliteConnection("Data Source=replica.db");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var p in parameters) cmd.Parameters.AddWithValue(p.Key, p.Value);
        cmd.ExecuteNonQuery();
        Console.WriteLine($"[{Now()}] Replication → SUCCESS");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[{Now()}] Replication → FAIL: {ex.Message}");
    }
}








static string Now() => DateTime.Now.ToString("HH:mm:ss.fff");
Response CreateCustomer(Dictionary<string, string> a)
{
    var name = a.GetValueOrDefault("name", "").Trim();
    var phone = a.GetValueOrDefault("phone", "").Trim();
    if (name == "") return Response.Fail("Укажите имя");
    if (phone == "") return Response.Fail("Укажите телефон");

    using var primaryConn = new SqliteConnection($"Data Source={dbPath}");
    using var replicaConn = new SqliteConnection($"Data Source={replicaDbPath}");
    primaryConn.Open();

    using var cmd = replicaConn.CreateCommand();
    cmd.CommandText = "INSERT INTO Customers (Name, Phone) VALUES ($n, $p); SELECT last_insert_rowid();";
    cmd.Parameters.AddWithValue("$n", name);
    cmd.Parameters.AddWithValue("$p", phone);
    long newId = (long)cmd.ExecuteScalar()!;
    return Response.Ok($"Клиент '{name}' добавлен в БД. ID = {newId}");
}
Response ShowCustomers()
{
    using var conn = new SqliteConnection("Data Source=flowers.db");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT Id, Name, Phone FROM Customers";
    using var reader = cmd.ExecuteReader();
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("Список клиентов (из БД):");
    while (reader.Read())
        sb.AppendLine($"  ID {reader.GetInt32(0)}: {reader.GetString(1)} ({reader.GetString(2)})");
    return Response.Ok(sb.ToString());
}


Response FailPrimary(int clientId)
{
    isPrimaryFailed = true;
    Console.WriteLine($"[{Now()}] Primary → UNAVAILABLE");
    Console.WriteLine($"[{Now()}] Failover → START");
    Console.WriteLine($"[{Now()}] Replica → AVAILABLE (переключение выполнено)");
    return Response.Ok("Primary сломан! Сервер переключился на Replica.");
}

Response RecoverPrimary()
{
    isPrimaryFailed = false;
    Console.WriteLine($"[{Now()}] Primary → RECOVERY");

    using var primaryConn = new SqliteConnection($"Data Source={dbPath}");
    using var replicaConn = new SqliteConnection($"Data Source={replicaDbPath}");
    primaryConn.Open(); replicaConn.Open();

    
    using var clear = primaryConn.CreateCommand();
    clear.CommandText = "DELETE FROM Orders; DELETE FROM Deliveries;";
    clear.ExecuteNonQuery();

    
    using var copyOrders = replicaConn.CreateCommand();
    copyOrders.CommandText = "SELECT Id, CustomerId, BouquetId, Quantity, Status FROM Orders";
    using var readerO = copyOrders.ExecuteReader();
    while (readerO.Read())
    {
        using var ins = primaryConn.CreateCommand();
        ins.CommandText = "INSERT INTO Orders (Id, CustomerId, BouquetId, Quantity, Status) VALUES ($i, $c, $b, $q, $s)";
        ins.Parameters.AddWithValue("$i", readerO.GetInt32(0));
        ins.Parameters.AddWithValue("$c", readerO.GetInt32(1));
        ins.Parameters.AddWithValue("$b", readerO.GetInt32(2));
        ins.Parameters.AddWithValue("$q", readerO.GetInt32(3));
        ins.Parameters.AddWithValue("$s", readerO.GetString(4));
        ins.ExecuteNonQuery();
    }
    readerO.Close();

    
    using var copyDel = replicaConn.CreateCommand();
    copyDel.CommandText = "SELECT Id, OrderId, Address, DeliveryTime, FloristId FROM Deliveries";
    using var readerD = copyDel.ExecuteReader();
    while (readerD.Read())
    {
        using var ins = primaryConn.CreateCommand();
        ins.CommandText = "INSERT INTO Deliveries (Id, OrderId, Address, DeliveryTime, FloristId) VALUES ($i, $o, $a, $t, $f)";
        ins.Parameters.AddWithValue("$i", readerD.GetInt32(0));
        ins.Parameters.AddWithValue("$o", readerD.GetInt32(1));
        ins.Parameters.AddWithValue("$a", readerD.GetString(2));
        ins.Parameters.AddWithValue("$t", readerD.IsDBNull(3) ? DBNull.Value : readerD.GetString(3));
        ins.Parameters.AddWithValue("$f", readerD.IsDBNull(4) ? DBNull.Value : readerD.GetInt32(4));
        ins.ExecuteNonQuery();
    }

    Console.WriteLine($"[{Now()}] Recovery → SYNCHRONIZATION SUCCESS");
    return Response.Ok("Primary восстановлен и синхронизирован с Replica.");
}

Response ToggleFloristSub()
{
    floristSub.IsAvailable = !floristSub.IsAvailable;
    string st = floristSub.IsAvailable ? "AVAILABLE" : "UNAVAILABLE";
    Console.WriteLine($"[Broker] Статус FloristService изменен: {st}");

    
    if (floristSub.IsAvailable)
    {
        brokerOrders.ResendRetryQueue(); 
    }

    return Response.Ok($"FloristService теперь {st}");
}


//
Response HandleConsensusElect()
{
    consensusSys.ElectLeader();
    return Response.Ok("Выборы проведены. Смотри консоль.");
}

Response HandleConsensusFail()
{
    // Ломаем текущего лидера (имитация отказа)
    if (consensusSys.CurrentLeader != null)
    {
        consensusSys.CurrentLeader.IsAvailable = false;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {consensusSys.CurrentLeader.Id} → FAILED");
        consensusSys.CheckHeartbeats(); // Запустится перевыбор
        return Response.Ok("Лидер сломан. Перевыборы проведены.");
    }
    return Response.Fail("Нет текущего лидера.");
}

Response HandleConsensusPropose(Dictionary<string, string> args)
{
    
    string votes = args.GetValueOrDefault("votes", "Y,Y,Y,Y,Y");

    consensusSys.ProposeValue("OrderStatus = 'DeliveryArranged'", votes);
    return Response.Ok("Предложение обработано. Смотри консоль.");
}
Response HandleNodeFail(int id) { consensusSys.FailNode(id); return Response.Ok($"Node {id} сломан."); }
Response HandleNodeRecover(int id) { consensusSys.RecoverNode(id); return Response.Ok($"Node {id} восстановлен."); }
Response HandleConsensusCheck() { consensusSys.CheckHeartbeats(); return Response.Ok("Heartbeat проверен."); }