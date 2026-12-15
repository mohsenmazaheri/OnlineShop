using OnlineShop.Api.Common;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;

namespace OnlineShop.Api.Endpoints;

/// <summary>The books: chart of accounts, journal and trial balance. Reading needs accounting.view, any change accounting.manage.</summary>
public static class AccountingEndpoints
{
    public static IEndpointRouteBuilder MapAccountingEndpoints(this IEndpointRouteBuilder app)
    {
        var view = app.MapGroup("/api/v1/admin/accounting").WithTags("Admin: accounting")
            .RequireAuthorization(Permissions.Policy(Permissions.AccountingView));
        var manage = app.MapGroup("/api/v1/admin/accounting").WithTags("Admin: accounting")
            .RequireAuthorization(Permissions.Policy(Permissions.AccountingManage));

        view.MapGet("/accounts", async (DateOnly? asOf, LedgerService ledger, CancellationToken ct) => TypedResults.Ok(await ledger.AccountsAsync(asOf, ct)))
            .WithName("ListLedgerAccounts").WithSummary("The chart of accounts in tree order with what was posted up to a date (headers add up their children).");
        manage.MapPost("/accounts", async (SaveAccountRequest request, LedgerService ledger, CancellationToken ct) => (await ledger.CreateAccountAsync(request, ct)).ToHttpResult())
            .Validate<SaveAccountRequest>().WithName("CreateLedgerAccount").WithSummary("Add an account (a sub-account goes under a header of the same kind).").Produces<Guid>();
        manage.MapPut("/accounts/{id:guid}", async (Guid id, SaveAccountRequest request, LedgerService ledger, CancellationToken ct) =>
                (await ledger.UpdateAccountAsync(id, request, ct)).ToHttpResult())
            .Validate<SaveAccountRequest>().WithName("UpdateLedgerAccount")
            .WithSummary("Change an account; one with entries keeps its kind and side, the shop's own accounts stay active.").Produces<Guid>();
        manage.MapDelete("/accounts/{id:guid}", async (Guid id, LedgerService ledger, CancellationToken ct) => (await ledger.DeleteAccountAsync(id, ct)).ToHttpResult())
            .WithName("DeleteLedgerAccount").WithSummary("Delete an account nothing was booked to, without sub-accounts and not one of the shop's own.");

        view.MapGet("/entries", async (DateOnly? from, DateOnly? to, Guid? accountId, string? q, JournalEntryStatus? status, int? page, LedgerService ledger, CancellationToken ct) =>
                TypedResults.Ok(await ledger.ListEntriesAsync(new EntryListQuery(from, to, accountId, q, status, page ?? 1), ct)))
            .WithName("ListJournalEntries").WithSummary("The journal: drafts first, then the newest posted entries, by dates, account, text or number.");
        view.MapGet("/entries/{id:guid}", async (Guid id, LedgerService ledger, CancellationToken ct) =>
                await ledger.GetEntryAsync(id, ct) is { } entry
                    ? TypedResults.Ok(entry)
                    : ResultExtensions.ToProblem(AppError.NotFound(AccountingErrors.EntryNotFound, "Entry not found.")))
            .WithName("GetJournalEntry").WithSummary("One entry with its lines and what may still be done with it.")
            .Produces<EntryView>().ProducesProblem(StatusCodes.Status404NotFound);
        manage.MapPost("/entries", async (SaveEntryRequest request, LedgerService ledger, CancellationToken ct) => (await ledger.CreateDraftAsync(request, ct)).ToHttpResult())
            .Validate<SaveEntryRequest>().WithName("CreateJournalEntry").WithSummary("Write a draft entry (not yet in the books).").Produces<Guid>();
        manage.MapPut("/entries/{id:guid}", async (Guid id, SaveEntryRequest request, LedgerService ledger, CancellationToken ct) =>
                (await ledger.UpdateDraftAsync(id, request, ct)).ToHttpResult())
            .Validate<SaveEntryRequest>().WithName("UpdateJournalEntry").WithSummary("Change a draft entry (a posted one never changes).").Produces<Guid>();
        manage.MapDelete("/entries/{id:guid}", async (Guid id, LedgerService ledger, CancellationToken ct) => (await ledger.DeleteDraftAsync(id, ct)).ToHttpResult())
            .WithName("DeleteJournalEntry").WithSummary("Delete a draft entry.");
        manage.MapPost("/entries/{id:guid}/post", async (Guid id, LedgerService ledger, CancellationToken ct) => (await ledger.PostDraftAsync(id, ct)).ToHttpResult())
            .WithName("PostJournalEntry").WithSummary("Put a balanced draft into the books; answers its number.").Produces<long>();
        manage.MapPost("/entries/{id:guid}/reverse", async (Guid id, ReverseEntryRequest request, LedgerService ledger, CancellationToken ct) =>
                (await ledger.ReverseAsync(id, request, ct)).ToHttpResult())
            .Validate<ReverseEntryRequest>().WithName("ReverseJournalEntry")
            .WithSummary("Undo a posted entry with a reversing entry (today by default); answers its number.").Produces<long>();

        view.MapGet("/trial-balance", async (DateOnly? asOf, LedgerService ledger, CancellationToken ct) => TypedResults.Ok(await ledger.TrialBalanceAsync(asOf, ct)))
            .WithName("GetTrialBalance").WithSummary("Every account's posted debits, credits and balance up to a date (today by default).");

        view.MapGet("/cash", async (DateOnly? from, DateOnly? to, CashKind? kind, Guid? accountId, string? q, int? page, CashService cash, CancellationToken ct) =>
                TypedResults.Ok(await cash.ListAsync(new CashListQuery(from, to, kind, accountId, q, page ?? 1), ct)))
            .WithName("ListCashTransactions").WithSummary("Expenses, receipts, payments and transfers, newest first, by dates, kind, account, text or entry number.");
        manage.MapPost("/cash", async (SaveCashRequest request, CashService cash, CancellationToken ct) => (await cash.CreateAsync(request, ct)).ToHttpResult())
            .Validate<SaveCashRequest>().WithName("CreateCashTransaction")
            .WithSummary("Book an expense, receipt, payment or transfer at once as a posted entry (reversing that entry voids it).").Produces<CashBooked>();

        view.MapGet("/settings", async (LedgerService ledger, CancellationToken ct) => TypedResults.Ok(await ledger.SettingsAsync(ct)))
            .WithName("GetAccountingSettings").WithSummary("The closed period and the books' currency.");
        manage.MapPut("/settings", async (SaveAccountingSettingsRequest request, LedgerService ledger, CancellationToken ct) =>
                TypedResults.Ok(await ledger.SaveSettingsAsync(request, ct)))
            .WithName("SaveAccountingSettings").WithSummary("Close the books up to a date (nothing posted on or before it); empty opens them.");
        return app;
    }
}
