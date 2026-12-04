using EduLab_Application.Services;
using Xunit;

namespace EduLab.Tests.Security;

public class OtpCapacityTests
{
    [Fact]
    public async Task CapacityPressure_DoesNotEvictActiveRateLimitOrOtp()
    {
        var store = new OtpSecurityStore(maxSecurityEntries: 2);
        Assert.True(store.TryReserveOtpSend("reset", "first@example.test").Allowed);
        store.StoreOtp("reset", "first@example.test", "123456", "user-1");

        Assert.False(store.TryReserveOtpSend("reset", "second@example.test").Allowed);
        Assert.False(store.TryReserveOtpSend("reset", "first@example.test").Allowed);
        Assert.Throws<InvalidOperationException>(() =>
            store.StoreOtp("reset", "second@example.test", "654321", "user-2"));

        Assert.True((await store.VerifyAndConsumeOtpAsync("reset", "first@example.test", "123456", "user-1")).Success);
        Assert.False((await store.VerifyAndConsumeOtpAsync("reset", "first@example.test", "123456", "user-1")).Success);
    }

    [Fact]
    public async Task ConcurrentReservations_NeverExceedCapacity()
    {
        var store = new OtpSecurityStore(maxSecurityEntries: 3);
        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            Task.Run(() => store.TryReserveOtpSend("reset", $"user{i}@example.test").Allowed)));
        Assert.Equal(3, results.Count(allowed => allowed));
    }

    [Fact]
    public void ExpiredFlags_AreReclaimedButLiveFlagsAreNotEvicted()
    {
        var store = new OtpSecurityStore(maxSecurityEntries: 1);
        store.SetVerificationFlag("expired", "old", TimeSpan.FromSeconds(-1));
        store.SetVerificationFlag("live", "value", TimeSpan.FromMinutes(1));

        Assert.Throws<InvalidOperationException>(() =>
            store.SetVerificationFlag("other", "value", TimeSpan.FromMinutes(1)));
        Assert.True(store.TryConsumeVerificationFlag("live", out var value));
        Assert.Equal("value", value);
        Assert.False(store.TryConsumeVerificationFlag("live", out _));
    }
}
