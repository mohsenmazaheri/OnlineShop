using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Sales;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class CreditNoteTests : DemoCatalogTestBase
{
    private SalesKit? _kit;

    private SalesKit Kit => _kit ??= new SalesKit(Database, Store) { StaffUserId = "staff-1" };

    private async Task<PlacedOrderView> PaidAsync(int quantity = 2, bool pay = true)
    {
        var number = await NumberOfAsync("DEMO-PHN-001");
        await using var db = Database.CreateContext();
        var owner = new CartOwner(null, CartService.NewGuestToken());
        await new CartService(db, Options.Create(Store)).AddAsync(owner, new AddToCartRequest(number, null, quantity), "en");
        var method = await db.ShippingMethods.Select(m => (Guid?)m.Id).FirstOrDefaultAsync()
            ?? (await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
                new SaveShippingMethodRequest([new LocalizedText("fa", "پست", null, null)], false, 5, 0, null, [], null, null, true, 0))).Value.Id;
        var checkout = Kit.Checkout(db);
        var total = (await checkout.QuoteAsync(owner, new CheckoutQuoteRequest("IR", method, null), "en")).Totals.Total;
        var address = new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false);
        var order = (await checkout.PlaceAsync(owner, new PlaceOrderRequest(method, null, address, false, "sara@example.com", null, null, null, null, total), "en")).Value;
        if (pay)
            await Kit.Lifecycle(db).MarkPaidAsync(order.Number, new OrderActionRequest(null));
        return order;
    }

    private static string KeyOf(PlacedOrderView order) => Uri.UnescapeDataString(order.Path[(order.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..]);

    [Theory]
    [InlineData(110, 10, 110, 0, 10)]      // all of it: all of the tax
    [InlineData(55, 10, 110, 0, 5)]        // half of it: half of the tax
    [InlineData(33.33, 10, 110, 2, 3.03)]  // rounded like the order's amounts
    [InlineData(50, 0, 100, 2, 0)]         // no tax
    [InlineData(10, 5, 0, 2, 0)]           // nothing was paid
    public void The_tax_share_follows_the_invoice(decimal amount, decimal tax, decimal total, int decimals, decimal expected) =>
        Assert.Equal(expected, CreditNoteService.TaxShare(amount, tax, total, decimals));

    [Fact]
    public async Task Every_refund_of_an_invoiced_order_gets_a_credit_note_in_its_own_sequence()
    {
        await SeedDemoAsync();
        await using (var setup = Database.CreateContext())
        {
            await new SalesSettingsService(setup).SaveAsync(new SalesSettingsView("Sara Trading LLC", "Valiasr 1, Tehran", "IR-123", null, 14));
            await new TaxSettingsService(setup).SaveAsync(new SaveTaxRequest(10, true));
        }
        var first = await PaidAsync(2);
        var second = await PaidAsync(1);
        await using var db = Database.CreateContext();
        var returns = Kit.Returns(db);
        var queries = Kit.Queries(db);
        var order = (await queries.GetForStaffAsync(first.Number))!;

        await returns.RefundAsync(first.Number, new RecordRefundRequest(order.Total / 2, "Card", null, null));
        await returns.RefundAsync(second.Number, new RecordRefundRequest(1, "Bank transfer", null, null));
        await returns.RefundAsync(first.Number, new RecordRefundRequest(1, "Bank transfer", null, null));

        var notes = await db.CreditNotes.OrderBy(c => c.Number).ToListAsync();
        Assert.Equal([1L, 2L, 3L], notes.Select(c => c.Number));
        var view = (await queries.GetForStaffAsync(first.Number))!;
        Assert.Equal([1L, 3L], view.Refunds.Select(r => r.CreditNote!.Value));

        var note = (await queries.GetCreditNoteAsync(first.Number, 1, null, KeyOf(first), staff: false))!;
        var invoice = (await queries.GetInvoiceAsync(first.Number, null, null, staff: true))!;
        Assert.Equal((invoice.Number, invoice.IssuedUtc), (note.InvoiceNumber, note.InvoiceIssuedUtc));
        Assert.Equal((order.Total / 2, CreditNoteService.TaxShare(order.Total / 2, order.Tax, order.Total, CheckoutPricing.DefaultDecimals(order.Currency))), (note.Amount, note.Tax));
        Assert.True(note.Tax > 0);
        Assert.Equal(("Sara Trading LLC", "IR-123", "Card"), (note.SellerName, note.SellerTaxNumber, note.Method));
        Assert.Empty(note.Lines);
        Assert.Null(note.ReturnNumber);

        // Another order's credit note, a wrong key or another customer: nothing.
        Assert.Null(await queries.GetCreditNoteAsync(first.Number, 2, null, null, staff: true));
        Assert.Null(await queries.GetCreditNoteAsync(first.Number, 1, null, KeyOf(second), staff: false));
        Assert.Null(await queries.GetCreditNoteAsync(first.Number, 1, "someone", null, staff: false));
    }

    [Fact]
    public async Task A_refund_for_a_return_lists_the_returned_items()
    {
        await SeedDemoAsync();
        var placed = await PaidAsync(2);
        await using var db = Database.CreateContext();
        var lifecycle = Kit.Lifecycle(db);
        await lifecycle.ShipAsync(placed.Number, new ShipOrderRequest("Post", "RR1"));
        await lifecycle.CompleteAsync(placed.Number, new OrderActionRequest(null));
        var queries = Kit.Queries(db);
        var line = Assert.Single((await queries.GetForStaffAsync(placed.Number))!.Lines);
        var returns = Kit.Returns(db);
        var id = (await queries.FindIdAsync(placed.Number, null, KeyOf(placed)))!.Value;
        await returns.RequestAsync(id, new RequestReturnRequest([new(line.Id, 1)], "Too big"));
        var request = Assert.Single((await queries.GetForStaffAsync(placed.Number))!.Returns);
        await returns.ApproveAsync(placed.Number, request.Id, new ReturnAnswerRequest(null));
        await returns.ReceiveAsync(placed.Number, request.Id, new ReturnAnswerRequest(null));
        await returns.RefundAsync(placed.Number, new RecordRefundRequest(line.UnitPrice, "Card", null, request.Id));

        var note = (await queries.GetCreditNoteAsync(placed.Number, 1, null, null, staff: true))!;
        Assert.Equal((long?)1, note.ReturnNumber);
        var item = Assert.Single(note.Lines);
        Assert.Equal((line.Name, line.Sku, 1, line.UnitPrice, line.UnitPrice), (item.Name, item.Sku, item.Quantity, item.UnitPrice, item.LineTotal));
    }

    [Fact]
    public async Task Missing_credit_notes_are_issued_later_and_money_that_never_became_an_invoice_gets_none()
    {
        await SeedDemoAsync();
        var paid = await PaidAsync(1);
        var unpaid = await PaidAsync(1, pay: false);
        await using var db = Database.CreateContext();
        var orderId = await db.Orders.Where(o => o.Number == paid.Number).Select(o => o.Id).SingleAsync();
        var unpaidId = await db.Orders.Where(o => o.Number == unpaid.Number).Select(o => o.Id).SingleAsync();
        // A refund recorded before credit notes existed, and money sent back for an order that has no invoice.
        db.Refunds.Add(new Refund { OrderId = orderId, Amount = 1, Method = "Card" });
        db.Refunds.Add(new Refund { OrderId = unpaidId, Amount = 1, Method = "Card" });
        await db.SaveChangesAsync();
        var service = Kit.CreditNotes(db);

        Assert.Equal(1, await service.IssueMissingAsync());
        Assert.Equal(0, await service.IssueMissingAsync());
        var note = await db.CreditNotes.SingleAsync();
        Assert.Equal((1L, orderId), (note.Number, note.OrderId));
    }
}
