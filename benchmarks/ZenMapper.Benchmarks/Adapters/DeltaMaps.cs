using DeltaMapper;

namespace ZenMapper.Benchmarks;

[GenerateMap(typeof(Order), typeof(OrderDto))]
[GenerateMap(typeof(OrderLine), typeof(OrderLineDto))]
[GenerateMap(typeof(GeoPoint), typeof(GeoPointDto))]
public partial class DeltaMaps;
