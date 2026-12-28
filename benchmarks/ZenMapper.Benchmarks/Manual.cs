using System.Runtime.InteropServices;

namespace ZenMapper.Benchmarks;

internal static class Handwritten
{
    internal static OrderDto Map(Order s) => new(s.Id, s.Customer, s.Quantity, s.Price, s.Total, s.Coupon, s.PlacedAt, s.Tax);
    internal static GeoPointDto Map(in GeoPoint s) => new(s.Lat, s.Lon, s.AltitudeMeters, s.Srid);

    internal static Invoice Map(Sale s) => new()
    {
        Id = s.Id,
        Customer = s.Customer,
        Quantity = s.Quantity,
        Price = s.Price,
        Total = s.Price * s.Quantity,
        Coupon = s.Coupon ?? "NONE",
        Status = (OrderState)s.Status,
        Memo = s.Status == State.Paid ? s.Memo : null
    };

    internal static ShipmentDto Map(Shipment s) => new()
    {
        Id = s.Id,
        Customer = s.Customer == null ? null : new ClientDto
        {
            Name = s.Customer.Name,
            Address = s.Customer.Address == null ? null : new AddressDto { City = s.Customer.Address.City }
        },
        CustomerAddressCity = s.Customer?.Address?.City
    };

    internal static List<OrderLineDto> Map(List<OrderLine> source)
    {
        var result = new List<OrderLineDto>(source.Count);
        foreach (var line in CollectionsMarshal.AsSpan(source))
            result.Add(new OrderLineDto(line.Id, line.Sku, line.Quantity, line.Price));
        return result;
    }

    internal static List<GeoPointDto> Map(List<GeoPoint> source)
    {
        var result = new List<GeoPointDto>(source.Count);
        foreach (var point in source) result.Add(Map(point));
        return result;
    }

    internal static OrderDto Map(Order s, OrderDto d)
    {
        d.Id = s.Id;
        d.Customer = s.Customer;
        d.Quantity = s.Quantity;
        d.Price = s.Price;
        d.Total = s.Total;
        d.Coupon = s.Coupon;
        d.PlacedAt = s.PlacedAt;
        d.Tax = s.Tax;
        return d;
    }

    internal static GeoPointDto[] Map(GeoPoint[] source, GeoPointDto[] destination)
    {
        for (var i = 0; i < source.Length; i++) destination[i] = Map(in source[i]);
        return destination;
    }

    internal static NoticeDto Map(Notice s) => s switch
    {
        Payment p => new PaymentDto(p.Id, p.Amount),
        Refund r => new RefundDto(r.Id, r.Reason),
        _ => throw new ArgumentException(nameof(s))
    };
}
