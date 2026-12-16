using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ASP_FINAL_PROJECT.Tests.Integration;

[Collection("Integration")]
public sealed class HealthChecksTest(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetStateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RedisUnavailable_Returns200DegradedAndKeepsApiServingCatalog()
    {
        using var customFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CacheConnectionString", "127.0.0.1:6399,abortConnect=false,connectTimeout=200");
        });
        using var client = customFactory.CreateClient();

        using var liveResponse = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        Assert.Equal("Healthy", await liveResponse.Content.ReadAsStringAsync());

        using var readyResponse = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
        var readyJson = await readyResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Degraded", readyJson.GetProperty("status").GetString());
        var checks = readyJson.GetProperty("checks");
        Assert.Equal("Healthy", checks.GetProperty("npgsql").GetString());
        Assert.Equal("Degraded", checks.GetProperty("redis").GetString());

        using var catalogResponse = await client.GetAsync("/catalog/lessons");
        Assert.Equal(HttpStatusCode.OK, catalogResponse.StatusCode);
        var lessons = await catalogResponse.Content.ReadFromJsonAsync<List<Lesson>>();
        Assert.NotNull(lessons);
    }
}
