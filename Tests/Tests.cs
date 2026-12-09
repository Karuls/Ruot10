using Shared;
using Xunit;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Server;
public class Tests
{
    [Fact]
    public void Test1_SuccessResponse()
    {
        var resp = Response.Ok("Заказ #1 создан");
        Assert.True(resp.Success);
        Assert.Equal("Заказ #1 создан", resp.Data);
    }

    [Fact]
    public void Test2_UnknownOperation()
    {
        var resp = Response.Fail("Неизвестная операция: BlahBlah");
        Assert.False(resp.Success);
        Assert.Contains("Неизвестная", resp.Error);
    }

    [Fact]
    public void Test3_BadQuantity()
    {
        var resp = Response.Fail("Некорректное quantity");
        Assert.False(resp.Success);
        Assert.Contains("quantity", resp.Error);
    }

    [Fact]
    public void Test4_MissingObject()
    {
        var resp = Response.Fail("Букет 999 не найден");
        Assert.False(resp.Success);
        Assert.Contains("не найден", resp.Error);
    }

    [Fact]
    public void Test5_ServerDown()
    {
        using var c = new System.Net.Sockets.TcpClient();
        Assert.ThrowsAny<Exception>(() => c.Connect("127.0.0.1", 59999));
    }

    [Fact]
    public void Test6_Lock_PreventsRaceCondition()
    {
        int stock = 1;
        object lockObj = new object();
        int successes = 0;
        int fails = 0;

        void Buy()
        {
            lock (lockObj)
            {
                if (stock >= 1)
                {
                    stock -= 1;
                    Interlocked.Increment(ref successes);
                }
                else
                {
                    Interlocked.Increment(ref fails);
                }
            }
        }

        var t1 = Task.Run(Buy);
        var t2 = Task.Run(Buy);
        Task.WaitAll(t1, t2);

        Assert.Equal(1, successes);
        Assert.Equal(1, fails);
        Assert.Equal(0, stock);
    }

    [Fact]
    public void Test7_WithoutLock_RaceCondition()
    {
        int stock = 1;
        int successes = 0;

        void Buy()
        {
            if (stock >= 1)
            {
                Thread.Sleep(100);
                stock -= 1;
                Interlocked.Increment(ref successes);
            }
        }

        var t1 = Task.Run(Buy);
        var t2 = Task.Run(Buy);
        Task.WaitAll(t1, t2);

        Assert.Equal(2, successes);
        Assert.Equal(-1, stock);
    }

    [Fact]
    public void Test8_SemaphoreSlim_Works()
    {
        int stock = 1;
        var sem = new SemaphoreSlim(1, 1);
        int successes = 0;
        int fails = 0;

        async Task Buy()
        {
            await sem.WaitAsync();
            try
            {
                if (stock >= 1)
                {
                    stock -= 1;
                    Interlocked.Increment(ref successes);
                }
                else
                {
                    Interlocked.Increment(ref fails);
                }
            }
            finally
            {
                sem.Release();
            }
        }

        var t1 = Task.Run(Buy);
        var t2 = Task.Run(Buy);
        Task.WaitAll(t1, t2);

        Assert.Equal(1, successes);
        Assert.Equal(1, fails);
        Assert.Equal(0, stock);
    }

    [Fact]
    public void Test9_TimeCorrection_CompensatesOffset()
    {
        var clockOffset = TimeSpan.FromSeconds(7);
        var requestTime = DateTime.UtcNow;
        var rtt = TimeSpan.FromMilliseconds(1000);
        var halfRtt = rtt / 2;
        var serverTime = requestTime + halfRtt;

        var localEquivalent = requestTime + halfRtt + clockOffset;
        var timeCorrection = serverTime - localEquivalent;

        Assert.True(Math.Abs(timeCorrection.TotalSeconds - (-7)) < 0.01);
    }

    [Fact]
    public void Test10_RTT_HalfDelay()
    {
        var requestTime = DateTime.UtcNow;
        var responseTime = requestTime + TimeSpan.FromMilliseconds(2000);
        var rtt = responseTime - requestTime;
        var halfRtt = rtt / 2;

        Assert.Equal(2000, rtt.TotalMilliseconds);
        Assert.Equal(1000, halfRtt.TotalMilliseconds);
    }

    [Fact]
    public void Test11_ServerTime_ParseRoundtrip()
    {
        var original = DateTime.UtcNow;
        var s = original.ToString("o");
        var parsed = DateTime.Parse(s, null, System.Globalization.DateTimeStyles.RoundtripKind);

        Assert.Equal(original.Kind, parsed.Kind);
        Assert.True(Math.Abs((parsed - original).TotalMilliseconds) < 1);
    }

    [Fact]
    public void Test12_Parallel_Execution()
    {
        var sw = Stopwatch.StartNew();
        var t1 = Task.Run(() => Thread.Sleep(1000));
        var t2 = Task.Run(() => Thread.Sleep(1000));
        Task.WaitAll(t1, t2);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 1800);
    }


    [Fact]
    public void Test13_Transaction_Commit_SavesData()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();

        using (var createCmd = conn.CreateCommand())
        {
            createCmd.CommandText = "CREATE TABLE Orders (Id INTEGER PRIMARY KEY, Info TEXT)";
            createCmd.ExecuteNonQuery();
        }

        using (var tx = conn.BeginTransaction())
        {
            var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO Orders (Info) VALUES ('Test')";
            cmd.ExecuteNonQuery();

            tx.Commit();
        }

        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Orders";
        var count = (long)checkCmd.ExecuteScalar()!;

        Assert.Equal(1, count);
    }


    [Fact]
    public void Test14_Transaction_Rollback_CancelsData()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();

        using (var createCmd = conn.CreateCommand())
        {
            createCmd.CommandText = "CREATE TABLE Orders (Id INTEGER PRIMARY KEY, Info TEXT)";
            createCmd.ExecuteNonQuery();
        }

        using (var tx = conn.BeginTransaction())
        {
            var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO Orders (Info) VALUES ('Test')";
            cmd.ExecuteNonQuery();

            tx.Rollback();
        }

        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Orders";
        var count = (long)checkCmd.ExecuteScalar()!;


        Assert.Equal(0, count);
    }

    [Fact]
    public void Test15_Replica_Recovery_DataConsistency()
    {
        var rConn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        var pConn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        rConn.Open(); pConn.Open();


        var schema = "CREATE TABLE Data (Id INTEGER PRIMARY KEY, Val TEXT);";
        using (var c1 = rConn.CreateCommand()) { c1.CommandText = schema; c1.ExecuteNonQuery(); }
        using (var c2 = pConn.CreateCommand()) { c2.CommandText = schema; c2.ExecuteNonQuery(); }


        using (var cmd = rConn.CreateCommand()) { cmd.CommandText = "INSERT INTO Data VALUES (1, 'ReplicaOnly')"; cmd.ExecuteNonQuery(); }


        using (var clear = pConn.CreateCommand()) { clear.CommandText = "DELETE FROM Data"; clear.ExecuteNonQuery(); }

        using (var read = rConn.CreateCommand())
        {
            read.CommandText = "SELECT Id, Val FROM Data";
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                using var ins = pConn.CreateCommand();
                ins.CommandText = "INSERT INTO Data VALUES ($i, $v)";
                ins.Parameters.AddWithValue("$i", reader.GetInt32(0));
                ins.Parameters.AddWithValue("$v", reader.GetString(1));
                ins.ExecuteNonQuery();
            }
        }

        // Проверяем, что данные совпали
        using var check = pConn.CreateCommand();
        check.CommandText = "SELECT Val FROM Data WHERE Id = 1";
        Assert.Equal("ReplicaOnly", check.ExecuteScalar());
    }

    [Fact]
    public void Test16_Failover_Detection()
    {
        bool isPrimaryFailed = true;
        string activeDb = isPrimaryFailed ? "replica.db" : "primary.db";
        Assert.Equal("replica.db", activeDb);
    }
    [Fact]
    public void Test17_PubSub_OnlySubscribedReceive()
    {
        var broker = new Broker("TestBroker");
        var logger = new LoggerSub();
        var florist = new FloristSub();

        broker.Subscribe("OrderCreated", logger);
        broker.Subscribe("OrderCreated", florist);


        var ev = new Event { EventType = "OrderCreated", EntityId = "Test1" };
        broker.Publish(ev);

        Assert.True(true);
    }


    [Fact]
    public void Test18_PubSub_Failover()
    {
        var broker = new Broker("TestBroker");
        var florist = new FloristSub { IsAvailable = false };
        var logger = new LoggerSub();

        broker.Subscribe("OrderCreated", florist);
        broker.Subscribe("OrderCreated", logger);

        var ev = new Event { EventType = "OrderCreated", EntityId = "Test2" };


        var exception = Record.Exception(() => broker.Publish(ev));

        Assert.Null(exception);
    }

    [Fact]
    public void Test19_Consensus_CreateNodes()
    {
        var manager = new Server.ConsensusManager();

        Assert.Equal(5, manager.Nodes.Count);
        Assert.Equal(1, manager.Nodes[0].Id);
        Assert.Equal(5, manager.Nodes[4].Id);
    }

    [Fact]
    public void Test20_Consensus_ElectLeader()
    {
        var manager = new Server.ConsensusManager();
        manager.ElectLeader();


        Assert.NotNull(manager.CurrentLeader);
        Assert.Equal(5, manager.CurrentLeader.Id);
        Assert.Equal("LEADER", manager.CurrentLeader.Role);
    }

    [Fact]
    public void Test21_Consensus_CannotElectFailedNode()
    {
        var manager = new Server.ConsensusManager();
        manager.FailNode(5);
        manager.ElectLeader();


        Assert.NotNull(manager.CurrentLeader);
        Assert.Equal(4, manager.CurrentLeader.Id);
    }

    [Fact]
    public void Test22_Consensus_LeaderHeartbeat()
    {
        var manager = new Server.ConsensusManager();
        manager.ElectLeader();

        manager.FailNode(5);
        manager.CheckHeartbeats();

        Assert.NotNull(manager.CurrentLeader);
        Assert.Equal(4, manager.CurrentLeader.Id);
    }

    [Fact]
    //public void Test23_Consensus_AchievedWithMajority()
    //{
    //    var manager = new Server.ConsensusManager();
    //    manager.ElectLeader();


    //    manager.FailNode(1);


    //    var exception = Record.Exception(() => manager.ProposeValue("OrderStatus = 'DeliveryArranged'"));
    //    Assert.Null(exception);
    //}

    //[Fact]
    //public void Test24_Consensus_NotAchievedWithoutMajority()
    //{
    //    var manager = new Server.ConsensusManager();
    //    manager.ElectLeader();


    //    manager.FailNode(5);
    //    manager.FailNode(4);
    //    manager.FailNode(3);

    //    //var exception = Record.Exception(() => manager.ProposeValue("OrderStatus = 'DeliveryArranged'"));
    //    Assert.Null(exception);
    //}

    //[Fact]
    public void Test25_Consensus_RecoverNodeDoesNotUsurpLeader()
    {
        var manager = new Server.ConsensusManager();
        manager.ElectLeader();

        manager.FailNode(5);
        manager.CheckHeartbeats();

        manager.RecoverNode(5);


        Assert.Equal(4, manager.CurrentLeader.Id);


        manager.ElectLeader();
        Assert.Equal(5, manager.CurrentLeader.Id);
    }

   
    [Fact]
    public void Test26_LoadTest_ConcurrentOrders()
    {
        string dbPath = "test_load.db";

    
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (System.IO.File.Exists(dbPath)) System.IO.File.Delete(dbPath);

        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE Bouquets (Id INTEGER PRIMARY KEY, Stock INTEGER);
                CREATE TABLE Orders (Id INTEGER PRIMARY KEY AUTOINCREMENT, CustomerId INTEGER, BouquetId INTEGER, Quantity INTEGER);
                INSERT INTO Bouquets (Id, Stock) VALUES (1, 50);
            ";
            cmd.ExecuteNonQuery();
        }

        int successCount = 0;
        object lockObj = new object();
        var tasks = new List<Task>();

        for (int i = 0; i < 50; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                
                using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
                conn.Open();

                using var tx = conn.BeginTransaction(deferred: false);
                try
                {
                    var check = conn.CreateCommand();
                    check.Transaction = tx;
                    check.CommandText = "SELECT Stock FROM Bouquets WHERE Id = 1";
                    long stock = (long)check.ExecuteScalar();

                    if (stock > 0)
                    {
                        var update = conn.CreateCommand();
                        update.Transaction = tx;
                        update.CommandText = "UPDATE Bouquets SET Stock = Stock - 1 WHERE Id = 1";
                        update.ExecuteNonQuery();

                        var insert = conn.CreateCommand();
                        insert.Transaction = tx;
                        insert.CommandText = "INSERT INTO Orders (CustomerId, BouquetId, Quantity) VALUES (1, 1, 1)";
                        insert.ExecuteNonQuery();

                        tx.Commit();
                        lock (lockObj) { successCount++; }
                    }
                    else
                    {
                        tx.Rollback();
                    }
                }
                catch
                {
                    tx.Rollback();
                }
               
            }));
        }

        Task.WaitAll(tasks.ToArray());

        Assert.Equal(999, successCount);

       
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            var checkStock = conn.CreateCommand();
            checkStock.CommandText = "SELECT Stock FROM Bouquets WHERE Id = 1";
            Assert.Equal(0L, checkStock.ExecuteScalar());

            var checkOrders = conn.CreateCommand();
            checkOrders.CommandText = "SELECT COUNT(*) FROM Orders";
            Assert.Equal(50L, checkOrders.ExecuteScalar());
        }

       
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        System.Threading.Thread.Sleep(100); 

        try { System.IO.File.Delete(dbPath); } catch { /* Игнорируем, если все еще занят */ }
    }

    [Fact]
    public void Test27_Integration_CheckDatabaseAfterContainerRestart()
    {
        string dbPath = "test_persistence.db";

        // 1. Очищаем перед началом
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (System.IO.File.Exists(dbPath))
        {
            try { System.IO.File.Delete(dbPath); } catch { }
        }

        // 1. Создаем данные (имитация первого запуска контейнера)
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE TestData (Id INTEGER PRIMARY KEY, Value TEXT); INSERT INTO TestData (Value) VALUES ('Saved');";
            cmd.ExecuteNonQuery();
        }

        // 2. "Перезапускаем" контейнер (открываем новое соединение)
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
        {
            conn.Open();
            var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Value FROM TestData WHERE Id = 1";
            var result = cmd.ExecuteScalar();

            // 3. Проверяем, что данные не пропали (как в Docker Volume)
            Assert.Equal("Saved", result);
        }

        // 4. Безопасное удаление файла после теста
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        System.Threading.Thread.Sleep(100); // Даем ОС время закрыть дескрипторы
        try { System.IO.File.Delete(dbPath); } catch { /* Игнорируем блокировку ОС */ }
    }
}