using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyBrain.Web.Data;
using MoneyBrain.Web.Domain.Entities;
using MoneyBrain.Web.Domain.Enums;
using Stripe;
using Stripe.Checkout;

namespace MoneyBrain.Web.Application.Licensing;

/// <summary>
/// Service for managing user licenses with Stripe integration.
/// </summary>
public class LicenseService : ILicenseService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly StripeSettings _stripeSettings;
    private readonly LicensingSettings _licensingSettings;
    private readonly ILogger<LicenseService> _logger;

    public LicenseService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        IOptions<StripeSettings> stripeSettings,
        IOptions<LicensingSettings> licensingSettings,
        ILogger<LicenseService> logger)
    {
        _contextFactory = contextFactory;
        _stripeSettings = stripeSettings.Value;
        _licensingSettings = licensingSettings.Value;
        _logger = logger;

        // Configure Stripe API key
        if (!string.IsNullOrEmpty(_stripeSettings.SecretKey))
        {
            StripeConfiguration.ApiKey = _stripeSettings.SecretKey;
        }
    }

    public async Task<LicenseInfo?> GetLicenseAsync(string userId, CancellationToken cancellationToken = default)
    {
        // If licensing is disabled, return an active license        
        if (!_licensingSettings.Enabled)
        {
            return new LicenseInfo
            {
                UserId = userId,
                Status = LicenseStatus.Active,
                PlanName = "Self-Hosted"
            };
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var license = await context.UserLicenses
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        if (license == null)
        {
            return null;
        }

        return MapToLicenseInfo(license);
    }

    public async Task<bool> HasValidLicenseAsync(string userId, CancellationToken cancellationToken = default)
    {
        // If licensing is disabled, everyone has access
        if (!_licensingSettings.Enabled)
        {
            return true;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var license = await context.UserLicenses
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        // If we have a valid license in the database, return true
        if (license != null && IsLicenseValid(license))
        {
            return true;
        }

        // License is invalid or doesn't exist - check with Stripe directly
        return await ValidateLicenseAsync(userId, cancellationToken);
    }

    public async Task<bool> ValidateLicenseAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (!_licensingSettings.Enabled)
        {
            return true;
        }

        if (string.IsNullOrEmpty(_stripeSettings.SecretKey))
        {
            // Can't validate without Stripe configured
            _logger.LogWarning("Stripe secret key not configured, cannot validate license for user {UserId}", userId);
            return false;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var license = await context.UserLicenses
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        // If we have an existing subscription ID, validate it directly
        if (!string.IsNullOrEmpty(license?.StripeSubscriptionId))
        {
            try
            {
                var subscriptionService = new SubscriptionService();
                var subscription = await subscriptionService.GetAsync(license.StripeSubscriptionId, cancellationToken: cancellationToken);

                if (IsMoneyBrainSubscription(subscription))
                {
                    UpdateLicenseFromSubscription(license, subscription);
                    license.LastValidatedAt = DateTime.UtcNow;
                    license.UpdatedAt = DateTime.UtcNow;

                    await context.SaveChangesAsync(cancellationToken);
                    return IsLicenseValid(license);
                }

                _logger.LogWarning("Stored subscription {SubscriptionId} for user {UserId} is not a MoneyBrain subscription, will try email lookup",
                    license.StripeSubscriptionId, userId);
            }
            catch (StripeException ex)
            {
                _logger.LogWarning(ex, "Failed to validate subscription {SubscriptionId} for user {UserId}, will try email lookup",
                    license.StripeSubscriptionId, userId);
            }
        }

        // Try to find the customer by email in Stripe
        return await ValidateLicenseByEmailAsync(context, userId, license, cancellationToken);
    }

    /// <summary>
    /// Validates license by looking up the user's email in Stripe and checking for active subscriptions.
    /// </summary>
    private async Task<bool> ValidateLicenseByEmailAsync(ApplicationDbContext context, string userId, UserLicense? existingLicense, CancellationToken cancellationToken)
    {
        // Get the user's email from Identity
        var user = await context.Users.FindAsync(new object?[] { userId }, cancellationToken);
        if (string.IsNullOrEmpty(user?.Email))
        {
            _logger.LogWarning("Cannot validate license for user {UserId}: no email found", userId);
            return false;
        }

        try
        {
            // The same Stripe account may hold customers and subscriptions for other products,
            // so only MoneyBrain subscriptions on any customer with this email count.
            var customerIds = new List<string>();
            if (!string.IsNullOrEmpty(existingLicense?.StripeCustomerId))
            {
                customerIds.Add(existingLicense.StripeCustomerId);
            }

            var customerService = new CustomerService();
            var customers = customerService.ListAutoPagingAsync(new CustomerListOptions
            {
                Email = user.Email,
                Limit = 100
            }, cancellationToken: cancellationToken);
            await foreach (var customer in customers.WithCancellation(cancellationToken))
            {
                if (!customerIds.Contains(customer.Id))
                {
                    customerIds.Add(customer.Id);
                }
            }

            if (customerIds.Count == 0)
            {
                _logger.LogDebug("No Stripe customer found for email {Email}", user.Email);
                return false;
            }

            var activeSubscription = await FindMoneyBrainSubscriptionAsync(customerIds, cancellationToken);

            if (activeSubscription == null)
            {
                // No valid subscription found - update existing license to expired if present
                if (existingLicense != null)
                {
                    existingLicense.Status = LicenseStatus.Expired;
                    existingLicense.LastValidatedAt = DateTime.UtcNow;
                    existingLicense.UpdatedAt = DateTime.UtcNow;
                    await context.SaveChangesAsync(cancellationToken);
                }
                _logger.LogDebug("No active MoneyBrain subscription found for email {Email}", user.Email);
                return false;
            }

            // We found a valid subscription - create or update the license record
            var license = existingLicense;
            if (license == null)
            {
                license = new UserLicense
                {
                    UserId = userId,
                    CreatedAt = DateTime.UtcNow
                };
                context.UserLicenses.Add(license);
            }

            license.StripeCustomerId = activeSubscription.CustomerId;
            license.StripeSubscriptionId = activeSubscription.Id;
            UpdateLicenseFromSubscription(license, activeSubscription);
            license.LastValidatedAt = DateTime.UtcNow;
            license.UpdatedAt = DateTime.UtcNow;

            await context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Validated license from Stripe for user {UserId}, subscription {SubscriptionId}", 
                userId, activeSubscription.Id);

            return IsLicenseValid(license);
        }
        catch (StripeException ex)
        {
            _logger.LogWarning(ex, "Failed to validate license from Stripe for user {UserId}", userId);
            // Return the existing license status if we have one, otherwise false
            return existingLicense != null && IsLicenseValid(existingLicense);
        }
    }

    public async Task<string> CreateCheckoutSessionAsync(string userId, string userEmail, string priceId, string successUrl, string cancelUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_stripeSettings.SecretKey))
        {
            throw new InvalidOperationException("Stripe is not configured.");
        }

        if (string.IsNullOrWhiteSpace(priceId) ||
            (priceId != _stripeSettings.CloudMonthlyPriceId && priceId != _stripeSettings.CloudAnnualPriceId))
        {
            throw new ArgumentException("The selected Stripe price is not configured for MoneyBrain Cloud.", nameof(priceId));
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var license = await context.UserLicenses
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        var billingInterval = priceId == _stripeSettings.CloudMonthlyPriceId ? "Monthly" : "Annual";
        var options = new SessionCreateOptions
        {
            PaymentMethodTypes = ["card"],
            Mode = "subscription",
            SuccessUrl = successUrl,
            CancelUrl = cancelUrl,
            CustomerEmail = string.IsNullOrEmpty(license?.StripeCustomerId) ? userEmail : null,
            Customer = license?.StripeCustomerId,
            ClientReferenceId = userId,
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Price = priceId,
                    Quantity = 1
                }
            ],
            SubscriptionData = new SessionSubscriptionDataOptions
            {
                TrialPeriodDays = _licensingSettings.TrialDays > 0 ? _licensingSettings.TrialDays : null,
                Metadata = new Dictionary<string, string>
                {
                    { "userId", userId },
                    { "planName", $"MoneyBrain Cloud - {billingInterval}" }
                }
            }
        };

        var sessionService = new SessionService();
        var session = await sessionService.CreateAsync(options, cancellationToken: cancellationToken);

        return session.Url;
    }

    public async Task<string?> CreateCustomerPortalSessionAsync(string userId, string returnUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_stripeSettings.SecretKey))
        {
            return null;
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var license = await context.UserLicenses
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        if (string.IsNullOrEmpty(license?.StripeCustomerId))
        {
            return null;
        }

        var options = new Stripe.BillingPortal.SessionCreateOptions
        {
            Customer = license.StripeCustomerId,
            ReturnUrl = returnUrl
        };

        var portalService = new Stripe.BillingPortal.SessionService();
        var session = await portalService.CreateAsync(options, cancellationToken: cancellationToken);

        return session.Url;
    }

    public async Task HandleWebhookAsync(string payload, string signature, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_stripeSettings.WebhookSecret))
        {
            throw new InvalidOperationException("Stripe webhook secret is not configured");
        }

        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(payload, signature, _stripeSettings.WebhookSecret);
        }
        catch (StripeException ex)
        {
            _logger.LogError(ex, "Failed to construct Stripe event from webhook");
            throw;
        }

        _logger.LogInformation("Processing Stripe webhook event: {EventType}", stripeEvent.Type);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        switch (stripeEvent.Type)
        {
            case "checkout.session.completed":
                await HandleCheckoutSessionCompletedAsync(context, stripeEvent, cancellationToken);
                break;

            case "customer.subscription.updated":
            case "customer.subscription.deleted":
                await HandleSubscriptionUpdatedAsync(context, stripeEvent, cancellationToken);
                break;

            case "invoice.paid":
                await HandleInvoicePaidAsync(context, stripeEvent, cancellationToken);
                break;

            case "invoice.payment_failed":
                await HandlePaymentFailedAsync(context, stripeEvent, cancellationToken);
                break;
        }
    }

    private async Task HandleCheckoutSessionCompletedAsync(ApplicationDbContext context, Event stripeEvent, CancellationToken cancellationToken)
    {
        var session = stripeEvent.Data.Object as Session;
        if (session == null) return;

        var userId = session.ClientReferenceId;
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(session.SubscriptionId)) return;

        // Checkout sessions from other products on the same Stripe account must not create a license.
        var subscriptionService = new SubscriptionService();
        var subscription = await subscriptionService.GetAsync(session.SubscriptionId, cancellationToken: cancellationToken);
        if (!IsMoneyBrainSubscription(subscription))
        {
            _logger.LogDebug("Ignoring checkout session {SessionId} for non-MoneyBrain subscription {SubscriptionId}", session.Id, subscription.Id);
            return;
        }

        var license = await context.UserLicenses
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        if (license == null)
        {
            license = new UserLicense
            {
                UserId = userId
            };
            context.UserLicenses.Add(license);
        }

        license.StripeCustomerId = session.CustomerId;
        license.StripeSubscriptionId = session.SubscriptionId;
        license.Status = LicenseStatus.Active;
        license.SubscriptionStartedAt = DateTime.UtcNow;
        license.UpdatedAt = DateTime.UtcNow;
        license.LastValidatedAt = DateTime.UtcNow;

        UpdateLicenseFromSubscription(license, subscription);

        await context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Activated license for user {UserId}", userId);
    }

    private async Task HandleSubscriptionUpdatedAsync(ApplicationDbContext context, Event stripeEvent, CancellationToken cancellationToken)
    {
        var subscription = stripeEvent.Data.Object as Subscription;
        if (subscription == null) return;

        if (subscription.Items?.Data is not { Count: > 0 })
        {
            subscription = await new SubscriptionService().GetAsync(subscription.Id, cancellationToken: cancellationToken);
        }

        if (!IsMoneyBrainSubscription(subscription))
        {
            // A stored subscription that was switched to another product no longer grants a license.
            var staleLicense = await context.UserLicenses
                .FirstOrDefaultAsync(l => l.StripeSubscriptionId == subscription.Id, cancellationToken);
            if (staleLicense != null)
            {
                staleLicense.Status = LicenseStatus.Expired;
                staleLicense.UpdatedAt = DateTime.UtcNow;
                await context.SaveChangesAsync(cancellationToken);
            }

            _logger.LogDebug("Ignoring Stripe subscription event for non-MoneyBrain subscription {SubscriptionId}", subscription.Id);
            return;
        }

        var userId = subscription.Metadata.TryGetValue("userId", out var id) ? id : null;
        if (string.IsNullOrEmpty(userId))
        {
            // Try to find by customer ID
            var license = await context.UserLicenses
                .FirstOrDefaultAsync(l => l.StripeSubscriptionId == subscription.Id, cancellationToken);
                
            if (license != null)
            {
                UpdateLicenseFromSubscription(license, subscription);
                license.UpdatedAt = DateTime.UtcNow;
                license.LastValidatedAt = DateTime.UtcNow;
                await context.SaveChangesAsync(cancellationToken);
            }
            return;
        }

        var userLicense = await context.UserLicenses
            .FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);

        if (userLicense != null)
        {
            UpdateLicenseFromSubscription(userLicense, subscription);
            userLicense.UpdatedAt = DateTime.UtcNow;
            userLicense.LastValidatedAt = DateTime.UtcNow;
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Extracts the invoice and its linked <see cref="UserLicense"/> from a Stripe event.
    /// Returns <c>null</c> if the event payload is not an invoice or has no subscription ID.
    /// </summary>
    private static async Task<(Invoice invoice, UserLicense? license)?> TryGetInvoiceLicenseAsync(ApplicationDbContext context, Event stripeEvent, CancellationToken cancellationToken)
    {
        if (stripeEvent.Data.Object is not Invoice invoice || string.IsNullOrEmpty(invoice.SubscriptionId))
            return null;

        var license = await context.UserLicenses
            .FirstOrDefaultAsync(l => l.StripeSubscriptionId == invoice.SubscriptionId, cancellationToken);

        return (invoice, license);
    }

    private async Task HandleInvoicePaidAsync(ApplicationDbContext context, Event stripeEvent, CancellationToken cancellationToken)
    {
        var result = await TryGetInvoiceLicenseAsync(context, stripeEvent, cancellationToken);
        if (result == null) return;

        var (invoice, license) = result.Value;

        if (license != null && license.Status != LicenseStatus.Active)
        {
            license.Status = LicenseStatus.Active;
            license.UpdatedAt = DateTime.UtcNow;
            await context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Reactivated license for subscription {SubscriptionId}", invoice.SubscriptionId);
        }
    }

    private async Task HandlePaymentFailedAsync(ApplicationDbContext context, Event stripeEvent, CancellationToken cancellationToken)
    {
        var result = await TryGetInvoiceLicenseAsync(context, stripeEvent, cancellationToken);
        if (result == null) return;

        var (invoice, license) = result.Value;

        if (license != null)
        {
            // Don't immediately expire - mark for grace period
            _logger.LogWarning("Payment failed for subscription {SubscriptionId}, user {UserId}",
                invoice.SubscriptionId, license.UserId);
        }
    }

    private async Task<Subscription?> FindMoneyBrainSubscriptionAsync(IReadOnlyList<string> customerIds, CancellationToken cancellationToken)
    {
        var subscriptionService = new SubscriptionService();

        // Prefer active, then trialing, then past_due (grace period).
        foreach (var status in new[] { "active", "trialing", "past_due" })
        {
            foreach (var customerId in customerIds)
            {
                var subscriptions = subscriptionService.ListAutoPagingAsync(new SubscriptionListOptions
                {
                    Customer = customerId,
                    Status = status,
                    Limit = 100
                }, cancellationToken: cancellationToken);

                await foreach (var subscription in subscriptions.WithCancellation(cancellationToken))
                {
                    if (IsMoneyBrainSubscription(subscription))
                    {
                        return subscription;
                    }
                }
            }
        }

        return null;
    }

    private bool IsMoneyBrainSubscription(Subscription subscription) =>
        IsMoneyBrainSubscription(subscription, _stripeSettings);

    /// <summary>
    /// Returns <c>true</c> when at least one subscription item uses a configured MoneyBrain Cloud price.
    /// The Stripe account can also hold subscriptions for other products, which must not grant a license.
    /// </summary>
    public static bool IsMoneyBrainSubscription(Subscription subscription, StripeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(settings);

        var items = subscription.Items?.Data;
        if (items is null)
        {
            return false;
        }

        return items.Any(item =>
            !string.IsNullOrEmpty(item.Price?.Id) &&
            (item.Price.Id == settings.CloudMonthlyPriceId || item.Price.Id == settings.CloudAnnualPriceId));
    }

    private void UpdateLicenseFromSubscription(UserLicense license, Subscription subscription)
    {
        license.Status = subscription.Status switch
        {
            "active" => LicenseStatus.Active,
            "trialing" => LicenseStatus.Trial,
            "canceled" => LicenseStatus.Cancelled,
            "past_due" => LicenseStatus.Active, // Keep active during grace period
            "unpaid" => LicenseStatus.Expired,
            _ => LicenseStatus.Invalid
        };

        // CurrentPeriodEnd is always set for active subscriptions
        if (subscription.CurrentPeriodEnd != default)
        {
            license.SubscriptionEndsAt = subscription.CurrentPeriodEnd;
        }

        // TrialEnd is nullable
        if (subscription.TrialEnd.HasValue)
        {
            license.TrialEndsAt = subscription.TrialEnd.Value;
        }

        if (subscription.Metadata.TryGetValue("planName", out var planName) &&
            !string.IsNullOrWhiteSpace(planName))
        {
            license.PlanName = planName;
            return;
        }

        // Fall back to the Stripe price label for subscriptions created before plan metadata was added.
        var firstItem = subscription.Items?.Data?.FirstOrDefault();
        if (firstItem?.Price?.Nickname != null)
        {
            license.PlanName = firstItem.Price.Nickname;
        }
        else if (firstItem?.Price?.Recurring?.Interval != null)
        {
            license.PlanName = firstItem.Price.Recurring.Interval switch
            {
                "month" => "Monthly",
                "year" => "Yearly",
                _ => "Subscription"
            };
        }
    }

    private bool IsLicenseValid(UserLicense license)
    {
        if (license.Status == LicenseStatus.Active || license.Status == LicenseStatus.Trial)
        {
            // Check if not expired
            if (license.Status == LicenseStatus.Trial && license.TrialEndsAt.HasValue)
            {
                return license.TrialEndsAt.Value > DateTime.UtcNow;
            }

            if (license.SubscriptionEndsAt.HasValue)
            {
                // Include grace period
                return license.SubscriptionEndsAt.Value.AddDays(_licensingSettings.GracePeriodDays) > DateTime.UtcNow;
            }

            return true;
        }

        // Check grace period for expired licenses
        if (license.Status == LicenseStatus.Expired && license.SubscriptionEndsAt.HasValue)
        {
            return license.SubscriptionEndsAt.Value.AddDays(_licensingSettings.GracePeriodDays) > DateTime.UtcNow;
        }

        return false;
    }

    private static LicenseInfo MapToLicenseInfo(UserLicense license)
    {
        return new LicenseInfo
        {
            UserId = license.UserId,
            Status = license.Status,
            StripeCustomerId = license.StripeCustomerId,
            StripeSubscriptionId = license.StripeSubscriptionId,
            PlanName = license.PlanName,
            ExpiresAt = license.SubscriptionEndsAt,
            TrialEndsAt = license.TrialEndsAt
        };
    }
}
