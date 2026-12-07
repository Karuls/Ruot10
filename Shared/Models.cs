namespace Shared;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
}

public class Bouquet
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public string Recipe { get; set; } = "";
}

public class Florist
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool Busy { get; set; }
}

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int BouquetId { get; set; }
    public int Quantity { get; set; }
    public string Status { get; set; } = "Created";
}

public class Delivery
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Address { get; set; } = "";
    public string? DeliveryTime { get; set; }
    public int? FloristId { get; set; }
}

public class Request
{
    public string Operation { get; set; } = "";
    public Dictionary<string, string> Args { get; set; } = new();
}

public class Response
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public string? Data { get; set; }

    public static Response Ok(string data) => new() { Success = true, Data = data };
    public static Response Fail(string err) => new() { Success = false, Error = err };
}