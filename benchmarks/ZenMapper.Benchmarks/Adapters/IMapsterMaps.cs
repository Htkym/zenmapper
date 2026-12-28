using Mapster;

namespace ZenMapper.Benchmarks;

[Mapper]
public interface IMapsterMaps
{
    OrderDto Map(Order source);
    OrderDto Map(Order source, OrderDto destination);
    GeoPointDto Map(GeoPoint source);
    List<GeoPointDto> Map(List<GeoPoint> source);
    List<OrderLineDto> Map(List<OrderLine> source);
    Invoice Map(Sale source);
    ShipmentDto Map(Shipment source);
    NoticeDto Map(Notice source);
}

public sealed class MapsterRules : IRegister
{
    public void Register(TypeAdapterConfig config)
    {
        config.NewConfig<Sale, Invoice>()
            .Map(d => d.Total, s => s.Price * s.Quantity)
            .Map(d => d.Coupon, s => s.Coupon ?? "NONE")
            .Map(d => d.Memo, s => s.Status == State.Paid ? s.Memo : null);
        config.NewConfig<Notice, NoticeDto>().Include<Payment, PaymentDto>().Include<Refund, RefundDto>();
    }
}
