using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoneyBrain.Web.Application.Licensing;
using MoneyBrain.Web.Data;
using Stripe;

namespace MoneyBrain.Web.Tests;

[TestClass]
public sealed class LicensingCheckoutTests
{
    [TestMethod]
    public async Task CreateCheckoutSessionAsync_RejectsUnconfiguredPriceId()
    {
        var service = new LicenseService(
            new UnexpectedDbContextFactory(),
            Options.Create(new StripeSettings
            {
                SecretKey = "test-key",
                CloudMonthlyPriceId = "price_cloud_monthly",
                CloudAnnualPriceId = "price_cloud_annual"
            }),
            Options.Create(new LicensingSettings()),
            NullLogger<LicenseService>.Instance);

        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            service.CreateCheckoutSessionAsync(
                "user-id",
                "user@example.com",
                "price_unconfigured",
                "https://example.com/success",
                "https://example.com/cancel"));
    }

    [TestMethod]
    [DataRow("price_cloud_monthly", true)]
    [DataRow("price_cloud_annual", true)]
    [DataRow("price_learnstack_pro", false)]
    public void IsMoneyBrainSubscription_MatchesOnlyConfiguredCloudPrices(string priceId, bool expected)
    {
        var settings = new StripeSettings
        {
            CloudMonthlyPriceId = "price_cloud_monthly",
            CloudAnnualPriceId = "price_cloud_annual"
        };

        Assert.AreEqual(expected, LicenseService.IsMoneyBrainSubscription(CreateSubscription(priceId), settings));
    }

    [TestMethod]
    public void IsMoneyBrainSubscription_RejectsEverythingWhenPricesAreNotConfigured()
    {
        Assert.IsFalse(LicenseService.IsMoneyBrainSubscription(CreateSubscription(string.Empty), new StripeSettings()));
    }

    [TestMethod]
    public void IsMoneyBrainSubscription_AcceptsSubscriptionWithAnyConfiguredItem()
    {
        var subscription = CreateSubscription("price_other");
        subscription.Items.Data.Add(new SubscriptionItem { Price = new Price { Id = "price_cloud_annual" } });

        Assert.IsTrue(LicenseService.IsMoneyBrainSubscription(subscription, new StripeSettings
        {
            CloudAnnualPriceId = "price_cloud_annual"
        }));
    }

    private static Subscription CreateSubscription(string priceId) => new()
    {
        Items = new StripeList<SubscriptionItem>
        {
            Data = [new SubscriptionItem { Price = new Price { Id = priceId } }]
        }
    };

    private sealed class UnexpectedDbContextFactory : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() =>
            throw new InvalidOperationException("The database should not be accessed for an unconfigured price.");

        public Task<ApplicationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The database should not be accessed for an unconfigured price.");
    }
}
