using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayPulse.Application.Common.Interfaces;
using PayPulse.Domain.Entities;
using PayPulse.Domain.Enums;

namespace PayPulse.Infrastructure.Persistence;

public static class PayPulseSeeder
{
    public static async Task SeedAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PayPulseDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedgerService>();

        if (await db.MerchantsSet.AnyAsync())
            return;

        await ledger.EnsurePlatformAccountsAsync("USD");

        var m1 = Merchant.Create("NileTech SaaS", "billing@niletech.io", "USD");
        var m2 = Merchant.Create("CairoCloud Commerce", "finance@cairocloud.com", "USD");
        var m3 = Merchant.Create("PulseStore Digital", "ops@pulsestore.dev", "USD");

        db.MerchantsSet.AddRange(m1, m2, m3);
        await db.SaveChangesAsync();

        await ledger.EnsureMerchantAccountsAsync(m1);
        await ledger.EnsureMerchantAccountsAsync(m2);
        await ledger.EnsureMerchantAccountsAsync(m3);

        var seedSamples = new[]
        {
            (Merchant: m1, Amount: 1490.00m, Email: "sara.ahmed@enterprise.co", Name: "Sara Ahmed", Desc: "Annual Pro Cloud Plan", Method: PaymentMethodType.StripeCheckout, Succeed: true, Idem: "seed-idem-001"),
            (Merchant: m2, Amount: 420.50m,  Email: "omar.khaled@shopper.io",  Name: "Omar Khaled", Desc: "Order #88412 — Electronics", Method: PaymentMethodType.CreditCard, Succeed: true, Idem: "seed-idem-002"),
            (Merchant: m1, Amount: 299.00m,  Email: "nadia.mansour@startup.eg", Name: "Nadia Mansour", Desc: "Monthly Team Workspace", Method: PaymentMethodType.DigitalWallet, Succeed: true, Idem: "seed-idem-003"),
            (Merchant: m3, Amount: 850.00m,  Email: "youssef.t@agency.net",    Name: "Youssef Tarek", Desc: "Enterprise UI Kit License", Method: PaymentMethodType.BankTransfer, Succeed: true, Idem: "seed-idem-004"),
            (Merchant: m2, Amount: 125.00m,  Email: "decline.test@card.io",    Name: "Test Declined", Desc: "Declined Card Demo", Method: PaymentMethodType.CreditCard, Succeed: false, Idem: "seed-idem-005"),
            (Merchant: m3, Amount: 640.00m,  Email: "mona.hassan@studio.co",   Name: "Mona Hassan", Desc: "API Credits Top-Up", Method: PaymentMethodType.StripeCheckout, Succeed: true, Idem: "seed-idem-006"),
        };

        foreach (var s in seedSamples)
        {
            var (fee, net) = s.Merchant.CalculateFees(s.Amount);
            var payment = Payment.Create(
                s.Merchant.Id,
                s.Amount,
                "USD",
                fee,
                net,
                s.Idem,
                s.Email,
                s.Method,
                s.Name,
                s.Desc);

            if (s.Succeed)
            {
                payment.MarkSucceeded($"pi_seed_{Guid.NewGuid():N}"[..24]);
                db.PaymentsSet.Add(payment);
                await db.SaveChangesAsync();
                await ledger.PostPaymentSuccessAsync(payment, s.Merchant);
            }
            else
            {
                payment.MarkFailed("Insufficient funds or card declined by issuing bank.");
                db.PaymentsSet.Add(payment);
                await db.SaveChangesAsync();
            }
        }
    }
}
