using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.Infrastructure.Providers.Fake;

/// <summary>
/// Invents trips. Schedules and prices are stable for a query; seats change every
/// <see cref="FakeProviderOptions.ChangeInterval"/>, the same way after a restart.
/// </summary>
public abstract class FakeTicketProvider(IOptions<FakeProviderOptions> options, TimeProvider timeProvider) : ITicketProvider
{
    private const int AvailablePercent = 30;

    public abstract string Name { get; }
    public abstract TransportType Transport { get; }

    protected abstract string Carrier { get; }
    protected abstract string TripPrefix { get; }
    protected abstract int TripsPerDay { get; }
    protected abstract (int Min, int Max) DurationMinutes { get; }
    protected abstract (int Min, int Max) PriceThousands { get; }

    public Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var route = $"{Name}|{query.FromCode}|{query.ToCode}";
        var period = timeProvider.GetUtcNow().UtcTicks / options.Value.ChangeInterval.Ticks;
        var fareClasses = Catalog.FareClassesFor(Transport);
        var offers = new List<TicketOffer>();

        for (var trip = 0; trip < TripsPerDay; trip++)
        {
            var seed = $"{route}|{trip}";
            var number = $"{TripPrefix}-{Pick(seed + "|number", 100, 999)}{trip}";

            // Spread trips over the day, in five-minute steps.
            var slot = 24 * 60 / TripsPerDay;
            var minute = (trip * slot + Pick(seed + "|departure", 0, slot - 1)) / 5 * 5;
            var departure = AtCity(query.Date.ToDateTime(TimeOnly.MinValue).AddMinutes(minute), query.FromCode);
            var arrival = departure.AddMinutes(Pick(seed + "|duration", DurationMinutes.Min, DurationMinutes.Max));
            var basePrice = Pick(seed + "|price", PriceThousands.Min, PriceThousands.Max) * 1000m;

            for (var level = 0; level < fareClasses.Count; level++)
            {
                var key = $"{number}|{query.Date:yyyy-MM-dd}|{fareClasses[level]}";
                var seats = Pick($"{route}|{key}|{period}|open", 0, 99) < AvailablePercent
                    ? Pick($"{route}|{key}|{period}|seats", 1, 20)
                    : 0;
                offers.Add(new TicketOffer(
                    key, Carrier, number, departure, TimeZoneInfo.ConvertTime(arrival, Zone(query.ToCode)),
                    fareClasses[level], basePrice * (level + 1), seats));
            }
        }

        return Task.FromResult<IReadOnlyList<TicketOffer>>(offers);
    }

    private static DateTimeOffset AtCity(DateTime local, string cityCode) => new(local, Zone(cityCode).GetUtcOffset(local));

    private static TimeZoneInfo Zone(string cityCode) =>
        TimeZoneInfo.FindSystemTimeZoneById(Catalog.FindCity(cityCode)?.TimeZoneId ?? "Asia/Tashkent");

    /// <summary>A stable pseudo-random number; string.GetHashCode differs between runs.</summary>
    private static int Pick(string seed, int min, int max)
    {
        var hash = BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
        return min + (int)(hash % (uint)(max - min + 1));
    }
}

public sealed class FakeTrainProvider(IOptions<FakeProviderOptions> options, TimeProvider timeProvider)
    : FakeTicketProvider(options, timeProvider)
{
    public override string Name => "fake-train";
    public override TransportType Transport => TransportType.Train;
    protected override string Carrier => "TEST temir yo'l";
    protected override string TripPrefix => "T";
    protected override int TripsPerDay => 4;
    protected override (int Min, int Max) DurationMinutes => (130, 900);
    protected override (int Min, int Max) PriceThousands => (80, 250);
}

public sealed class FakeFlightProvider(IOptions<FakeProviderOptions> options, TimeProvider timeProvider)
    : FakeTicketProvider(options, timeProvider)
{
    public override string Name => "fake-flight";
    public override TransportType Transport => TransportType.Flight;
    protected override string Carrier => "TEST avia";
    protected override string TripPrefix => "F";
    protected override int TripsPerDay => 3;
    protected override (int Min, int Max) DurationMinutes => (60, 300);
    protected override (int Min, int Max) PriceThousands => (500, 3000);
}

public sealed class FakeBusProvider(IOptions<FakeProviderOptions> options, TimeProvider timeProvider)
    : FakeTicketProvider(options, timeProvider)
{
    public override string Name => "fake-bus";
    public override TransportType Transport => TransportType.Bus;
    protected override string Carrier => "TEST avtobus";
    protected override string TripPrefix => "B";
    protected override int TripsPerDay => 6;
    protected override (int Min, int Max) DurationMinutes => (180, 1080);
    protected override (int Min, int Max) PriceThousands => (50, 180);
}
