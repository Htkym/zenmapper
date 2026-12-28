using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ZenMapper.EntityFrameworkCore.Tests;

public sealed class Order
{
    public int Id { get; set; }
    public int Price { get; set; }
    public int Quantity { get; set; }
    public Address? ShippingAddress { get; set; }
    public string? CouponCode { get; set; }
    public string? InternalNote { get; set; }
    [MapSensitive] public string? SecretHash { get; set; }
}

public sealed class Address
{
    public int Id { get; set; }
    public string? City { get; set; }
    public Country? Country { get; set; }
}

public sealed class Country
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

public sealed record OrderDto
{
    public int Id { get; init; }
    public int Total { get; init; }
    public string? ShippingAddressCity { get; init; }
    public string? Country { get; init; }
    public string CouponCode { get; init; } = "";
    public string? InternalNote { get; init; }
}

public class OrderProfile : Profile
{
    public OrderProfile() => CreateMap<Order, OrderDto>()
        .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
        .ForMember(d => d.Country, o => o.MapFrom(s => s.ShippingAddress?.Country?.Name))
        .ForMember(d => d.CouponCode, o => o.NullSubstitute("NONE"))
        .ForMember(d => d.InternalNote, o => o.Ignore())
        .EnableProjection();
}

public sealed class ProjectionTests
{
    private sealed class Store(DbContextOptions<Store> options) : DbContext(options)
    {
        public DbSet<Order> Orders => Set<Order>();
    }

    private sealed class Commands : DbCommandInterceptor
    {
        public List<string> Queries { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Queries.Add(command.CommandText);
            return new(result);
        }
    }

    [Fact]
    public async Task SqlSelectsOnlyMappedValuesAndPreservesNulls()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var commands = new Commands();
        await using var store = new Store(new DbContextOptionsBuilder<Store>().UseSqlite(connection).AddInterceptors(commands).Options);
        await store.Database.EnsureCreatedAsync(ct);
        var orders = new Order[]
        {
            new() { Id = 1, Price = 5, Quantity = 7, ShippingAddress = new() { City = "Tokyo", Country = new() { Name = "JP" } }, CouponCode = "A" },
            new() { Id = 2, ShippingAddress = new() { City = "Paris" } },
            new() { Id = 3, InternalNote = "private", SecretHash = "hash" }
        };
        store.Orders.AddRange(orders);
        await store.SaveChangesAsync(ct);
        store.ChangeTracker.Clear();
        commands.Queries.Clear();
        var query = store.Orders.Where(o => o.Id > 0).OrderBy(o => o.Id);
        var rows = await query.ProjectTo<Order, OrderDto, OrderToOrderDtoProjector>().ToListAsync(ct);
        var sql = Assert.Single(commands.Queries);
        Assert.Contains("SELECT", sql);
        Assert.Contains("LEFT JOIN", sql);
        Assert.Contains("COALESCE", sql);
        Assert.Contains("*", sql);
        Assert.DoesNotContain("InternalNote", sql);
        Assert.DoesNotContain("SecretHash", sql);
        Assert.Empty(store.ChangeTracker.Entries());
        Assert.Equal(orders.Select(o => OrderProfileMaps.MapToOrderDto(o)), rows);
        Assert.Equal(35, rows[0].Total);
        Assert.Equal("JP", rows[0].Country);
        Assert.Equal("NONE", rows[2].CouponCode);
        Assert.Null(rows[1].Country);
        Assert.Null(rows[2].ShippingAddressCity);
        Assert.Equal(rows, AppZenMapper.Default.ProjectTo<Order, OrderDto>(orders.AsQueryable()).ToList());
    }
}
