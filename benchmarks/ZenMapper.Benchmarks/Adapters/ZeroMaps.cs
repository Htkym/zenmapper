using ZeroAlloc.Mapping;

namespace ZenMapper.Benchmarks;

[Map<Order, OrderDto>]
public static partial class ZeroOrders
{
    public static partial void Map(Order src, OrderDto existingDst);
}

[Map<OrderLine, OrderLineDto>]
public static partial class ZeroLines;

[Map<GeoPoint, GeoPointDto>]
public static partial class ZeroPoints;

[TryMap<RawImportRow, ParsedImportRow>]
public static partial class ZeroImports;

[PolymorphicMap<Notice, NoticeDto>]
[Map<Payment, PaymentDto>]
[Map<Refund, RefundDto>]
public static partial class ZeroPayments;
