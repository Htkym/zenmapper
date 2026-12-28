using Riok.Mapperly.Abstractions;

namespace ZenMapper.Benchmarks;

[Mapper]
public static partial class MapperlyMaps
{
    public static partial OrderDto Map(Order source);
    public static partial void Map(Order source, OrderDto target);
    public static partial GeoPointDto Map(GeoPoint source);
    public static partial GeoPointDto[] Map(GeoPoint[] source);
    public static partial List<GeoPointDto> Map(List<GeoPoint> source);
    public static partial List<OrderLineDto> Map(List<OrderLine> source);
    public static partial ShipmentDto Map(Shipment source);

    [MapPropertyFromSource(nameof(Invoice.Total), Use = nameof(Total))]
    [MapPropertyFromSource(nameof(Invoice.Coupon), Use = nameof(Coupon))]
    [MapPropertyFromSource(nameof(Invoice.Memo), Use = nameof(Memo))]
    public static partial Invoice Map(Sale source);

    [MapDerivedType<Payment, PaymentDto>]
    [MapDerivedType<Refund, RefundDto>]
    public static partial NoticeDto Map(Notice source);

    private static decimal Total(Sale source) => source.Price * source.Quantity;
    private static string Coupon(Sale source) => source.Coupon ?? "NONE";
    private static string? Memo(Sale source) => source.Status == State.Paid ? source.Memo : null;
}
