namespace ZenMapper.Benchmarks;

public sealed class ZenProfile : Profile
{
    public ZenProfile()
    {
        CreateMap<Order, OrderDto>().ConstructUsing(static _ => new OrderDto());
        CreateMap<PatchOrderRequest, MutableOrder>().EnablePatch();
        CreateMap<RawImportRow, ParsedImportRow>()
            .ForMember(d => d.Id, o => o.TryParseFrom(s => s.Id, "invalid-id"))
            .ForMember(d => d.Price, o => o.TryParseFrom(s => s.Price, "invalid-price"))
            .ForMember(d => d.Quantity, o => o.TryParseFrom(s => s.Quantity, "invalid-quantity"))
            .EnableTryMap();
        CreateMap<GeoPoint, GeoPointDto>();
        CreateMap<OrderLine, OrderLineDto>().ConstructUsing(static _ => new OrderLineDto());
        CreateMap<Sale, Invoice>()
            .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
            .ForMember(d => d.Status, o => o.MapFrom(s => (OrderState)s.Status))
            .ForMember(d => d.Coupon, o => o.NullSubstitute("NONE"))
            .ForMember(d => d.Memo, o => o.Condition(s => s.Status == State.Paid));
        CreateMap<Shipment, ShipmentDto>().ConstructUsing(static _ => new ShipmentDto());
        CreateMap<Client, ClientDto>().ConstructUsing(static _ => new ClientDto());
        CreateMap<Address, AddressDto>().ConstructUsing(static _ => new AddressDto());
        CreateMap<Payment, PaymentDto>().ConstructUsing(static _ => new PaymentDto());
        CreateMap<Refund, RefundDto>().ConstructUsing(static _ => new RefundDto());
        CreateMap<Notice, NoticeDto>()
            .Include<Payment, PaymentDto>()
            .Include<Refund, RefundDto>();
    }
}

[ZenMapperComposition(typeof(ZenProfile))]
public sealed partial class AppZenMapper;

[ZenMapperComposition(typeof(ConstructorProfile))]
public sealed partial class ConstructorMapper;

public sealed class ConstructorProfile : Profile
{
    public ConstructorProfile()
    {
        CreateMap<Order, OrderDto>();
        CreateMap<OrderLine, OrderLineDto>();
        CreateMap<Shipment, ShipmentDto>();
        CreateMap<Client, ClientDto>();
        CreateMap<Address, AddressDto>();
        CreateMap<Payment, PaymentDto>();
        CreateMap<Refund, RefundDto>();
        CreateMap<Notice, NoticeDto>()
            .Include<Payment, PaymentDto>()
            .Include<Refund, RefundDto>();
    }
}
