using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>A shop that turned no optional feature on: the storefront is told so and the endpoint does not exist.</summary>
public sealed class OptionalFeaturesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Image_search_is_off_by_default()
    {
        using var client = factory.CreateClient();
        var store = await client.GetFromJsonAsync<JsonElement>("/api/v1/store");
        Assert.Equal(0, store.GetProperty("features").GetArrayLength());

        using var photo = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0]);
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var form = new MultipartFormDataContent { { photo, "file", "photo.jpg" } };
        await RefusedAsync(await client.PostAsync("/api/v1/catalog/image-search", form), "image_search.unavailable");
    }

    private static async Task RefusedAsync(HttpResponseMessage response, string code)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
    }
}
