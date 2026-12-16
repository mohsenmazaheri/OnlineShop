using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;

namespace OnlineShop.UnitTests.TestSupport;

/// <summary>Store settings for services built by hand: the configuration as given, nothing changed by the admin.</summary>
internal static class TestStoreSettings
{
    public static StoreSettingsState For(StoreOptions? store = null, AuthOptions? auth = null, StoreSettingsValues? values = null)
    {
        var state = new StoreSettingsState(Options.Create(store ?? new StoreOptions()), Options.Create(auth ?? new AuthOptions()));
        if (values is not null)
            state.Update(values);
        return state;
    }

    public static StoreTime Time(TimeProvider clock, IStoreSettings? settings = null) => new(clock, settings ?? For());
}
