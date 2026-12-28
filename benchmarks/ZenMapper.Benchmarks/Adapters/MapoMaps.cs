using Mapo.Attributes;

namespace ZenMapper.Benchmarks;

[Mapper]
public partial class MapoMaps
{
    public partial OrderDto Map(Order source);
    public partial OrderLineDto Map(OrderLine source);
    public partial List<OrderLineDto> Map(List<OrderLine> source);
    public partial Invoice Map(Sale source);
    public partial PaymentDto Map(Payment source);
    public partial RefundDto Map(Refund source);

    [MapDerived(typeof(Payment), typeof(PaymentDto))]
    [MapDerived(typeof(Refund), typeof(RefundDto))]
    public partial NoticeDto Map(Notice source);
    public partial AddressDto Map(Address source);
    public partial ClientDto Map(Client source);
    public partial ShipmentDto Map(Shipment source);

    static void Configure(IMapConfig<Shipment, ShipmentDto> config)
    {
        config.Map(d => d.CustomerAddressCity, s => s.Customer == null || s.Customer.Address == null ? null : s.Customer.Address.City);
    }

    static void Configure(IMapConfig<Sale, Invoice> config)
    {
        config.Map(d => d.Total, s => s.Price * s.Quantity);
        config.Map(d => d.Coupon, s => s.Coupon ?? "NONE");
        config.Map(d => d.Status, s => (OrderState)s.Status);
        config.Map(d => d.Memo, s => s.Status == State.Paid ? s.Memo : null);
    }
}

[Mapper]
public partial class MapoUpdate
{
    public partial void ApplyUpdate(Order source, OrderDto target);
}
