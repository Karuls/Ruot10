using System;
using System.Collections.Generic;
using System.Linq;

namespace Server;



public class Node
{
    public int Id { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string Role { get; set; } = "FOLLOWER";

    public Node(int id) { Id = id; }
    public bool Ping() => IsAvailable;
    
}


public class ConsensusManager
{
    public List<Node> Nodes { get; private set; } = new();
    public Node CurrentLeader { get; private set; }

    public ConsensusManager()
    {
        for (int i = 1; i <= 5; i++) Nodes.Add(new Node(i));
    }

    
    public void ElectLeader()
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] --- Election started ---");
        foreach (var n in Nodes) n.Role = "FOLLOWER"; 

        var available = Nodes.Where(n => n.IsAvailable).ToList();
        foreach (var n in Nodes)
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {n.Id} {(n.IsAvailable ? "AVAILABLE" : "FAILED")}");

        if (available.Count == 0)
        {
            CurrentLeader = null;
            Console.WriteLine("No available nodes. No leader.");
            return;
        }

        
        CurrentLeader = available.OrderByDescending(n => n.Id).First();
        CurrentLeader.Role = "LEADER";
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {CurrentLeader.Id} elected as LEADER");
    }

    
    public void CheckHeartbeats()
    {
        if (CurrentLeader == null) return;

        bool isAlive = CurrentLeader.Ping();
        if (!isAlive)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {CurrentLeader.Id} HEARTBEAT TIMEOUT!");
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {CurrentLeader.Id} → FAILED");
            
            ElectLeader();
        }
        else
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Heartbeat OK. Leader Node {CurrentLeader.Id} is ALIVE.");
        }
    }


    
    public void ProposeValue(string value, string votesString)
    {
        if (CurrentLeader == null || !CurrentLeader.IsAvailable)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] No leader. Cannot propose.");
            return;
        }

        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Leader Node {CurrentLeader.Id} → PROPOSE {value}");
        Console.WriteLine("--------------------------------------------------");

        int yesVotes = 0;
        int noVotes = 0;

        
        var votes = votesString.Split(',');
        int voteIndex = 0;

        foreach (var node in Nodes)
        {
            if (!node.IsAvailable)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {node.Id} → NO RESPONSE (FAILED)");
                continue;
            }

            
            string currentVote = voteIndex < votes.Length ? votes[voteIndex].Trim().ToUpper() : "N";
            voteIndex++;

            if (currentVote == "Y")
            {
                yesVotes++;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {node.Id} → YES");
            }
            else
            {
                noVotes++;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {node.Id} → NO");
            }
        }

        Console.WriteLine("--------------------------------------------------");

        int majority = 3;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] YES = {yesVotes}, NO = {noVotes}");
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Majority = {majority}");

        if (yesVotes >= majority)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] CONSENSUS ACHIEVED");

            try
            {
                string dbPath = Environment.GetEnvironmentVariable("DB_PATH") ?? "primary.db";
                using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE Orders SET Status = 'DeliveryArranged' WHERE Id = 1";
                cmd.ExecuteNonQuery();
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] DB UPDATE SUCCESS: Статус заказа #1 изменен в БД");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] DB ERROR: {ex.Message}");
            }
        }
        else
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] CONSENSUS NOT ACHIEVED");
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] БД НЕ ИЗМЕНЕНА: нет большинства голосов.");
        }
    }
    public void FailNode(int id)
    {
        var n = Nodes.FirstOrDefault(x => x.Id == id);
        if (n != null)
        {
            n.IsAvailable = false;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {id} is now FAILED (manually)");
        }
    }

    public void RecoverNode(int id)
    {
        var n = Nodes.FirstOrDefault(x => x.Id == id);
        if (n != null)
        {
            n.IsAvailable = true;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Node {id} is now AVAILABLE (manually)");
        }
    }
}