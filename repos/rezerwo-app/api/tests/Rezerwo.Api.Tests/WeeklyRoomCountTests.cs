using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private const string Confirmed = "confirmed";
    private const string Cancelled = "cancelled";

    // Warsaw is UTC+1 and Lisbon UTC+0 on this date; Lisbon is still before 06:00 on Monday.
    private const string MondayBeforeLisbonWeekStart = "2026-11-30T05:30:00Z";

    private static async Task<Dictionary<int, int>> GetCounts(
        ApiFactory app,
        string clock,
        string query = ""
    )
    {
        app.Clock.AdjustTime(DateTimeOffset.Parse(clock));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        var rooms = await client.GetFromJsonAsync<JsonElement[]>($"/rooms{query}");
        return rooms!.ToDictionary(
            r => r.GetProperty("id").GetInt32(),
            r => r.GetProperty("weekly_booking_count").GetInt32()
        );
    }

    private static async Task ResetBookings(ApiFactory app)
    {
        using var client = app.CreateClient();
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync("DELETE FROM bookings");
    }

    private static async Task Book(ApiFactory app, int roomId, string startUtc, string status = Confirmed)
    {
        var start = DateTime.SpecifyKind(DateTime.Parse(startUtc).ToUniversalTime(), DateTimeKind.Utc);
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc) "
                + "VALUES(@roomId,1,1,'t',1,@start,@end,@status,0,0,@created)",
            new
            {
                roomId,
                start,
                end = start.AddHours(1),
                status,
                created = start.AddDays(-2),
            }
        );
    }

    [Test]
    public async Task Counts_use_each_office_week_boundaries()
    {
        using var app = new ApiFactory();
        await ResetBookings(app);

        // Warsaw week: [2026-11-30T05:00Z, 2026-12-07T05:00Z)
        await Book(app, 1, "2026-11-30T05:00:00Z");
        await Book(app, 1, "2026-11-30T04:59:00Z");
        await Book(app, 2, "2026-12-07T04:59:00Z");
        await Book(app, 2, "2026-12-07T05:00:00Z");
        // Lisbon week: [2026-11-23T06:00Z, 2026-11-30T06:00Z)
        await Book(app, 7, "2026-11-23T06:00:00Z");
        await Book(app, 7, "2026-11-23T05:59:00Z");
        await Book(app, 8, "2026-11-30T05:59:00Z");
        await Book(app, 8, "2026-11-30T06:00:00Z");

        var counts = await GetCounts(app, MondayBeforeLisbonWeekStart);

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1, [2] = 1, [3] = 0, [4] = 0, [5] = 0,
                    [7] = 1, [8] = 1, [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Lisbon_moves_to_the_new_week_at_six_local()
    {
        using var app = new ApiFactory();
        await ResetBookings(app);
        await Book(app, 7, "2026-11-30T06:00:00Z");
        await Book(app, 7, "2026-11-29T23:00:00Z");

        var before = await GetCounts(app, "2026-11-30T05:59:00Z", "?officeId=2");
        var atStart = await GetCounts(app, "2026-11-30T06:00:00Z", "?officeId=2");

        Assert.That(before[7], Is.EqualTo(1));
        Assert.That(atStart[7], Is.EqualTo(1));
        Assert.That(atStart.Keys, Is.EquivalentTo(new[] { 7, 8, 9 }));
    }

    [Test]
    public async Task Warsaw_week_follows_daylight_saving_offset()
    {
        using var app = new ApiFactory();
        await ResetBookings(app);
        // Monday 2026-07-06 06:00 in Warsaw is 04:00Z (UTC+2).
        await Book(app, 1, "2026-07-06T04:00:00Z");
        await Book(app, 1, "2026-07-06T03:59:00Z");
        await Book(app, 1, "2026-07-13T03:59:00Z");
        await Book(app, 1, "2026-07-13T04:00:00Z");

        var counts = await GetCounts(app, "2026-07-08T10:00:00Z", "?officeId=1");

        Assert.That(counts[1], Is.EqualTo(2));
    }

    [Test]
    public async Task Cancelled_and_overlapping_bookings_are_not_counted()
    {
        using var app = new ApiFactory();
        await ResetBookings(app);
        await Book(app, 1, "2026-12-02T09:00:00Z", Cancelled);
        await Book(app, 1, "2026-12-02T11:00:00Z");
        // Starts before the Warsaw week and runs into it.
        var overlappingStart = DateTime.SpecifyKind(DateTime.Parse("2026-11-30T04:30:00Z").ToUniversalTime(), DateTimeKind.Utc);
        await using (var c = app.Services.GetRequiredService<Db>().Open())
            await c.ExecuteAsync(
                "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                    + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc) "
                    + "VALUES(2,1,1,'t',1,@start,@end,'confirmed',0,0,@start)",
                new { start = overlappingStart, end = overlappingStart.AddHours(2) }
            );

        var counts = await GetCounts(app, "2026-12-01T09:00:00Z", "?officeId=1");

        Assert.That(counts[1], Is.EqualTo(1));
        Assert.That(counts[2], Is.EqualTo(0));
        Assert.That(counts[3], Is.EqualTo(0));
    }

    [Test]
    public async Task Filters_keep_working_with_counts()
    {
        using var app = new ApiFactory();
        await ResetBookings(app);
        await Book(app, 1, "2026-12-02T09:00:00Z");
        await Book(app, 3, "2026-12-02T09:00:00Z");
        await Book(app, 3, "2026-12-03T09:00:00Z");
        await Book(app, 8, "2026-12-02T09:00:00Z");
        await Book(app, 4, "2026-12-02T09:00:00Z");

        var office = await GetCounts(app, "2026-12-01T09:00:00Z", "?officeId=2");
        var equipment = await GetCounts(app, "2026-12-01T09:00:00Z", "?equipment=TABLICA");
        var both = await GetCounts(app, "2026-12-01T09:00:00Z", "?officeId=1&equipment=Tablica");

        Assert.That(office, Is.EqualTo(new Dictionary<int, int> { [7] = 0, [8] = 1, [9] = 0 }));
        Assert.That(equipment, Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 0, [3] = 2, [8] = 1 }));
        Assert.That(both, Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 0, [3] = 2 }));
    }

    [Test]
    public async Task Only_the_rooms_list_returns_the_count()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");

        var availability = await client.GetStringAsync("/rooms/1/availability?date=2026-12-02");
        var offices = await client.GetStringAsync("/offices");

        Assert.That(availability, Does.Not.Contain("weekly_booking_count"));
        Assert.That(offices, Does.Not.Contain("weekly_booking_count"));
    }
}
