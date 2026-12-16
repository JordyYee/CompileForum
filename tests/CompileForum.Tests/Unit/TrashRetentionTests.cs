using CompileForum.Web.Services.Discussions;

namespace CompileForum.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class TrashRetentionTests
{
    private static readonly DateTime DeletedAt = new(2026, 1, 10, 9, 0, 0);

    [Theory]
    [InlineData("2026-07-02 09:00", 8, false)]
    [InlineData("2026-07-03 09:00", 7, true)]
    [InlineData("2026-07-09 20:00", 1, true)]
    [InlineData("2026-07-11 09:00", 0, true)]
    public void For_剩餘天數_七天以內要標示(string now, int expectedDays, bool expectedNear)
    {
        var retention = TrashRetention.For(DeletedAt, DateTime.Parse(now, System.Globalization.CultureInfo.InvariantCulture))!;

        Assert.Equal(new DateTime(2026, 7, 10, 9, 0, 0), retention.ExpiresAt);
        Assert.Equal(expectedDays, retention.DaysLeft);
        Assert.Equal(expectedNear, retention.IsNearExpiry);
    }

    [Fact]
    public void For_沒有刪除時間_回傳null() => Assert.Null(TrashRetention.For(null, DeletedAt));
}
