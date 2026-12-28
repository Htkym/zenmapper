using Mapster;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ZMapper;

namespace ZenMapper.Benchmarks;

internal static class RuntimeMappers
{
    internal static AutoMapper.IMapper Auto() =>
        new AutoMapper.MapperConfiguration(c => c.AddProfile<AutoProfile>(), NullLoggerFactory.Instance).CreateMapper();

    internal static MapsterMapper.IMapper Mapster()
    {
        var config = new TypeAdapterConfig();
        new MapsterRules().Register(config);
        return new MapsterMapper.Mapper(config);
    }

    internal static DeltaMapper.IMapper Delta() =>
        DeltaMapper.MapperConfiguration.Create(c => c.UseGeneratedMaps()).CreateMapper();

    internal static ServiceProvider Provider() =>
        new ServiceCollection()
            .AddZenMapper()
            .AddSingleton(ConstructorMapper.Default)
            .AddZMapper()
            .AddSingleton(static _ => Auto())
            .AddSingleton(static _ => Mapster())
            .AddSingleton(static _ => Delta())
            .BuildServiceProvider();
}

internal sealed class AutoProfile : AutoMapper.Profile
{
    public AutoProfile()
    {
        CreateMap<Order, OrderDto>();
        CreateMap<OrderLine, OrderLineDto>();
        CreateMap<GeoPoint, GeoPointDto>();
        CreateMap<Sale, Invoice>()
            .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
            .ForMember(d => d.Status, o => o.MapFrom(s => (OrderState)s.Status))
            .ForMember(d => d.Coupon, o => o.NullSubstitute("NONE"))
            .ForMember(d => d.Memo, o => o.Condition(s => s.Status == State.Paid));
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
