using OnlineShop.Api.Common;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Customers;

namespace OnlineShop.Api.Endpoints;

/// <summary>Customer accounts in the back office: find and view (customers.view), suspend and let in again (customers.manage).</summary>
public static class CustomerAdminEndpoints
{
    public static IEndpointRouteBuilder MapCustomerAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var view = app.MapGroup("/api/v1/admin/customers").WithTags("Admin: customers")
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView));

        view.MapGet("/", async (string? q, int? page, CustomerAdminService customers, CancellationToken ct) =>
                TypedResults.Ok(await customers.ListAsync(q, page ?? 1, ct)))
            .WithName("ListCustomers")
            .WithSummary("Customer accounts (no staff), the newest first, searched by name, email or phone number.");

        view.MapGet("/{userId}", async (string userId, CustomerAdminService customers, CancellationToken ct) =>
                (await customers.GetAsync(userId, ct)).ToHttpResult())
            .WithName("GetCustomer")
            .WithSummary("One customer with their newest orders and their addresses.")
            .Produces<CustomerDetails>().ProducesProblem(StatusCodes.Status404NotFound);

        var manage = view.MapGroup("/{userId}").RequireAuthorization(Permissions.Policy(Permissions.CustomersManage));
        manage.MapPost("/suspend", async (string userId, CustomerAdminService customers, CancellationToken ct) =>
                (await customers.SuspendAsync(userId, ct)).ToHttpResult())
            .WithName("SuspendCustomer")
            .WithSummary("Block every sign-in of a customer; open sessions end within a minute. Their orders stay.")
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        manage.MapPost("/reactivate", async (string userId, CustomerAdminService customers, CancellationToken ct) =>
                (await customers.ReactivateAsync(userId, ct)).ToHttpResult())
            .WithName("ReactivateCustomer")
            .WithSummary("Let a suspended customer sign in again.")
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }
}
