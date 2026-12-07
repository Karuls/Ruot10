using System.Text;
using System.Text.Json;

namespace Shared;

public static class Protocol
{
    public const int Port = 5050;

    public static string Serialize<T>(T obj) => JsonSerializer.Serialize(obj);

    public static T? Deserialize<T>(string json)
    {
        
        if (string.IsNullOrWhiteSpace(json))
            return default;

        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }
    public static string ReadLine(Stream s)
    {
        var sb = new StringBuilder();
        int b;
        try
        {
            while ((b = s.ReadByte()) != -1)
            {
                if (b == '\n') break;
                sb.Append((char)b);
            }
        }
        catch (System.IO.IOException)
        {
        
            return "";
        }
        catch (System.Net.Sockets.SocketException)
        {
            return "";
        }
        return sb.ToString();
    }

    public static void WriteLine(Stream s, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        s.Write(bytes, 0, bytes.Length);
        s.Flush();
    }
}