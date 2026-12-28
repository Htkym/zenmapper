using ZMapper;

namespace ZenMapper.Benchmarks;

public sealed partial class ZProfile : IMapperProfile
{
    public void Configure(MapperConfiguration config)
    {
        config.CreateMap<Order, OrderDto>();
        config.CreateMap<OrderLine, OrderLineDto>();
        config.CreateMap<GeoPoint, GeoPointDto>()
            .ConvertUsing(p => new global::ZenMapper.Benchmarks.GeoPointDto(p.Lat, p.Lon, p.AltitudeMeters, p.Srid));
        config.CreateMap<Sale, Invoice>()
            .ForMember(d => d.Total, o => o.MapFrom(src => src.Price * src.Quantity))
            .ForMember(d => d.Coupon, o => o.MapFrom(src => src.Coupon ?? "NONE"))
            .ForMember(d => d.Status, o => o.MapFrom(src => (global::ZenMapper.Benchmarks.OrderState)src.Status))
            .ForMember(d => d.Memo, o => o.MapFrom(src => src.Status == global::ZenMapper.Benchmarks.State.Paid ? src.Memo : null));
        config.CreateMap<Address, AddressDto>();
        config.CreateMap<Client, ClientDto>();
        config.CreateMap<Shipment, ShipmentDto>()
            .ForMember(d => d.CustomerAddressCity, o => o.MapFrom(src => src.Customer == null || src.Customer.Address == null ? null : src.Customer.Address.City));
    }
}
