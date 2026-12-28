namespace ZenMapper.Benchmarks;

internal static class Inputs
{
    internal static readonly Order Order = new()
    {
        Id = 417,
        Customer = "Avery",
        Quantity = 3,
        Price = 17.50m,
        Total = 52.50m,
        Coupon = "SALE",
        PlacedAt = new DateTime(2026, 12, 27, 9, 14, 12, DateTimeKind.Utc),
        Tax = 0.08
    };

    internal static readonly Order Other = new()
    {
        Id = 502,
        Customer = "Mira",
        Quantity = 8,
        Price = 6.75m,
        Total = 54m,
        Coupon = null,
        PlacedAt = new DateTime(2026, 12, 28, 8, 7, 6, DateTimeKind.Utc),
        Tax = 0.1
    };

    internal static readonly GeoPoint Point = new(35.6812, 139.7671, 5, 4326);
    internal static readonly GeoPoint[] Points = Enumerable.Range(0, 1000)
        .Select(i => new GeoPoint(Point.Lat - i * 0.001, Point.Lon + i * 0.002, i * 8, 4326 + i % 2))
        .ToArray();

    internal static readonly Sale[] Sales =
    [
        new() { Id = 81, Price = 2.74m, Quantity = 15, Customer = "K", Status = State.Paid, Memo = "Express" },
        new() { Id = 34, Price = 23.09m, Quantity = 1, Customer = "P", Status = State.Cancelled, Memo = "Private", Coupon = "FOUR" }
    ];

    internal static readonly Shipment[] Shipments =
    [
        new() { Id = 1, Customer = new Client { Name = "Kai", Address = new Address { City = "Osaka" } } },
        new() { Id = 2, Customer = new Client { Name = "Mia" } },
        new() { Id = 3 },
        new() { Id = 4, Customer = new Client { Name = "Aya", Address = new Address { City = "Kobe" } } }
    ];

    internal static readonly Notice[] Notices = [new Payment { Id = 9, Amount = 15 }, new Refund { Id = 3, Reason = "Return" }];

    internal static List<OrderLine> Lines(int count) => Enumerable.Range(0, count)
        .Select(i => new OrderLine { Id = 1000 + i, Quantity = 1 + i % 7, Price = 3.05m + i, Sku = $"part-{i:D4}" })
        .ToList();
}
