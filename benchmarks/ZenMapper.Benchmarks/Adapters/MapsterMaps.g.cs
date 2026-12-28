using System.Collections.Generic;
using ZenMapper.Benchmarks;

namespace ZenMapper.Benchmarks
{
    public partial class MapsterMaps : IMapsterMaps
    {
        public OrderDto Map(Order p1)
        {
            return p1 == null ? null : new OrderDto()
            {
                Id = p1.Id,
                Customer = p1.Customer,
                Quantity = p1.Quantity,
                Price = p1.Price,
                Total = p1.Total,
                Coupon = p1.Coupon,
                PlacedAt = p1.PlacedAt,
                Tax = p1.Tax
            };
        }
        public OrderDto Map(Order p2, OrderDto p3)
        {
            if (p2 == null)
            {
                return null;
            }
            OrderDto result = p3 ?? new OrderDto();

            result.Id = p2.Id;
            result.Customer = p2.Customer;
            result.Quantity = p2.Quantity;
            result.Price = p2.Price;
            result.Total = p2.Total;
            result.Coupon = p2.Coupon;
            result.PlacedAt = p2.PlacedAt;
            result.Tax = p2.Tax;
            return result;

        }
        public GeoPointDto Map(GeoPoint p4)
        {
            return new GeoPointDto(p4.Lat, p4.Lon, p4.AltitudeMeters, p4.Srid) {};
        }
        public List<GeoPointDto> Map(List<GeoPoint> p5)
        {
            if (p5 == null)
            {
                return null;
            }
            List<GeoPointDto> result = new List<GeoPointDto>(p5.Count);

            int i = 0;
            int len = p5.Count;

            while (i < len)
            {
                GeoPoint item = p5[i];
                result.Add(new GeoPointDto(item.Lat, item.Lon, item.AltitudeMeters, item.Srid) {});
                i++;
            }
            return result;

        }
        public List<OrderLineDto> Map(List<OrderLine> p6)
        {
            if (p6 == null)
            {
                return null;
            }
            List<OrderLineDto> result = new List<OrderLineDto>(p6.Count);

            int i = 0;
            int len = p6.Count;

            while (i < len)
            {
                OrderLine item = p6[i];
                result.Add(item == null ? null : new OrderLineDto()
                {
                    Id = item.Id,
                    Sku = item.Sku,
                    Quantity = item.Quantity,
                    Price = item.Price
                });
                i++;
            }
            return result;

        }
        public Invoice Map(Sale p7)
        {
            return p7 == null ? null : new Invoice()
            {
                Id = p7.Id,
                Customer = p7.Customer,
                Quantity = p7.Quantity,
                Price = p7.Price,
                Total = p7.Price * (decimal)p7.Quantity,
                Coupon = p7.Coupon ?? "NONE",
                Status = (OrderState)p7.Status,
                Memo = (long)p7.Status == 1L ? p7.Memo : null
            };
        }
        public ShipmentDto Map(Shipment p8)
        {
            return p8 == null ? null : new ShipmentDto()
            {
                Id = p8.Id,
                Customer = p8.Customer == null ? null : new ClientDto()
                {
                    Name = p8.Customer.Name,
                    Address = p8.Customer.Address == null ? null : new AddressDto() {City = p8.Customer.Address.City}
                },
                CustomerAddressCity = p8.Customer != null && p8.Customer.Address != null ? p8.Customer.Address.City : null
            };
        }
        public NoticeDto Map(Notice p9)
        {
            Payment p10 = p9 as Payment;

            if (p10 != null)
            {
                return funcMain1(p10);
            }
            Refund p11 = p9 as Refund;

            if (p11 != null)
            {
                return funcMain2(p11);
            }

            if (p9 == null)
            {
                return null;
            }
            NoticeDto result = new NoticeDto();

            result.Id = p9.Id;
            return result;

        }

        private PaymentDto funcMain1(Payment p12)
        {
            if (p12 == null)
            {
                return null;
            }
            PaymentDto result = new PaymentDto();

            result.Amount = p12.Amount;
            result.Id = p12.Id;
            return result;

        }

        private RefundDto funcMain2(Refund p13)
        {
            if (p13 == null)
            {
                return null;
            }
            RefundDto result = new RefundDto();

            result.Reason = p13.Reason;
            result.Id = p13.Id;
            return result;

        }
    }
}
