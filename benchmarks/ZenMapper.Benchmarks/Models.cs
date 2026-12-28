namespace ZenMapper.Benchmarks;

public sealed class Order
{
    public long Id { get; set; }
    public string Customer { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Total { get; set; }
    public string? Coupon { get; set; }
    public DateTime PlacedAt { get; set; }
    public double Tax { get; set; }
}

public sealed class OrderDto
{
    public OrderDto() { }

    public OrderDto(long Id, string Customer, long Quantity, decimal Price, decimal Total, string? Coupon, DateTime PlacedAt, double Tax)
    {
        this.Id = Id;
        this.Customer = Customer;
        this.Quantity = Quantity;
        this.Price = Price;
        this.Total = Total;
        this.Coupon = Coupon;
        this.PlacedAt = PlacedAt;
        this.Tax = Tax;
    }

    public long Id { get; set; }
    public string Customer { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Total { get; set; }
    public string? Coupon { get; set; }
    public DateTime PlacedAt { get; set; }
    public double Tax { get; set; }
}

public readonly record struct GeoPoint(double Lat, double Lon, int AltitudeMeters, int Srid);
public readonly record struct GeoPointDto(double Lat, double Lon, int AltitudeMeters, int Srid);

public sealed class OrderLine
{
    public long Id { get; set; }
    public string Sku { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Price { get; set; }
}

public sealed class OrderLineDto
{
    public OrderLineDto() { }

    public OrderLineDto(long Id, string Sku, long Quantity, decimal Price)
    {
        this.Id = Id;
        this.Sku = Sku;
        this.Quantity = Quantity;
        this.Price = Price;
    }

    public long Id { get; set; }
    public string Sku { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Price { get; set; }
}

public enum State : long { Pending, Paid, Cancelled }
public enum OrderState : long { Pending, Paid, Cancelled }

public sealed class Sale
{
    public long Id { get; set; }
    public string Customer { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Price { get; set; }
    public string? Coupon { get; set; }
    public State Status { get; set; }
    public string? Memo { get; set; }
}

public sealed class Invoice
{
    public long Id { get; set; }
    public string Customer { get; set; } = "";
    public long Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Total { get; set; }
    public string Coupon { get; set; } = "";
    public OrderState Status { get; set; }
    public string? Memo { get; set; }
}

public sealed class Shipment
{
    public long Id { get; set; }
    public Client? Customer { get; set; }
}

public sealed class Client
{
    public string Name { get; set; } = "";
    public Address? Address { get; set; }
}

public sealed class Address
{
    public string City { get; set; } = "";
}

public sealed class ShipmentDto
{
    public ShipmentDto() { }

    public ShipmentDto(long Id, ClientDto? Customer, string? CustomerAddressCity)
    {
        this.Id = Id;
        this.Customer = Customer;
        this.CustomerAddressCity = CustomerAddressCity;
    }

    public long Id { get; set; }
    public ClientDto? Customer { get; set; }
    public string? CustomerAddressCity { get; set; }
}

public sealed class ClientDto
{
    public ClientDto() { }

    public ClientDto(string Name, AddressDto? Address)
    {
        this.Name = Name;
        this.Address = Address;
    }

    public string Name { get; set; } = "";
    public AddressDto? Address { get; set; }
}

public sealed class AddressDto
{
    public AddressDto() { }

    public AddressDto(string City)
    {
        this.City = City;
    }

    public string City { get; set; } = "";
}

public class Notice
{
    public long Id { get; set; }
}

public sealed class Payment : Notice
{
    public int Amount { get; set; }
}

public class NoticeDto
{
    public long Id { get; set; }
}

public sealed class PaymentDto : NoticeDto
{
    public PaymentDto() { }

    public PaymentDto(long Id, int Amount)
    {
        this.Id = Id;
        this.Amount = Amount;
    }

    public int Amount { get; set; }
}

public sealed class Refund : Notice
{
    public string Reason { get; set; } = "";
}

public sealed class RefundDto : NoticeDto
{
    public RefundDto() { }

    public RefundDto(long Id, string Reason)
    {
        this.Id = Id;
        this.Reason = Reason;
    }

    public string Reason { get; set; } = "";
}

public sealed record RawImportRow(string Id, string Price, string Quantity, string Currency);
public readonly record struct ParsedImportRow(long Id, decimal Price, int Quantity, string Currency);
