using ASP_FINAL_PROJECT.Data;
using ASP_FINAL_PROJECT.DTOS;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

namespace ASP_FINAL_PROJECT.Tests.Integration;

[Collection("Integration")]
public sealed class ApiTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetStateAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private static async Task<Lesson> SeedPublishedLessonAsync(AppDbContext db)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"host-{Guid.NewGuid():N}"
        };

        var lesson = new Lesson
        {
            Id = Guid.NewGuid(),
            CreatorId = user.Id,
            HostId = user.Id,
            Name = $"HTTP Test Lesson {Guid.NewGuid():N}",
            Description = "Seeded for catalog HTTP integration test",
            Address = "Online",
            StartDate = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(1).AddHours(2),
            CreationDate = DateTime.UtcNow,
            Capacity = 10,
            Status = LessonStatus.Published
        };

        db.Users.Add(user);
        db.Lessons.Add(lesson);
        await db.SaveChangesAsync();
        return lesson;
    }
    private static async Task<Lesson> SeedDraftLesson(Guid ownerId, AppDbContext db)
    {
        var user = new ApplicationUser
        {
            Id = ownerId.ToString(),
            UserName = $"host-{Guid.NewGuid():N}"
        };

        var lesson = new Lesson
        {
            Id = Guid.NewGuid(),
            CreatorId = user.Id,
            HostId = user.Id,
            Name = $"HTTP Test Lesson {Guid.NewGuid():N}",
            Description = "Seeded for catalog HTTP integration test",
            Address = "Online",
            StartDate = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(1).AddHours(2),
            CreationDate = DateTime.UtcNow,
            Capacity = 10,
            Status = LessonStatus.Draft
        };

        db.Users.Add(user);
        db.Lessons.Add(lesson);
        await db.SaveChangesAsync();
        return lesson;
    }

    [Fact]
    public async Task GetLessons_Returns200AndContainsSeededLesson()
    {
        Lesson seeded;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            seeded = await SeedPublishedLessonAsync(db);
        }

        using var client = factory.CreateClient();
        var response = await client.GetAsync("/catalog/lessons");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lessons = await response.Content.ReadFromJsonAsync<List<Lesson>>();
        Assert.NotNull(lessons);
        Assert.Contains(lessons, l => l.Id == seeded.Id && l.Name == seeded.Name);
    }

    [Fact]
    public async Task GetLessons_WhenFromIsGreaterOrEqualTo_Returns400()
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/catalog/lessons?from=2026-10-11&to=2026-09-21");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostLessons_AnonymousWithoutAntiforgery_Returns400()
    {
        using var client = factory.CreateClient();
        var dto = new PostLessonDTO(
            "Unauthorized lesson",
            "Should be blocked by antiforgery middleware",
            "Online",
            DateTime.UtcNow.AddDays(1),
            DateTime.UtcNow.AddDays(2),
            Guid.NewGuid().ToString(),
            10);

        var response = await client.PostAsJsonAsync("/catalog/lessons", dto);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
    [Fact]
    public async Task PublishLesson_AnonymousWithCsrf_Returns401()
    {
        Lesson draftLesson;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            draftLesson = await SeedDraftLesson(Guid.NewGuid(), db);
        }

        using var client = factory.CreateClient();

        var csrfResult = await client.GetAsync("/auth/csrf");
        csrfResult.EnsureSuccessStatusCode();
        var json = await csrfResult.Content.ReadFromJsonAsync<JsonElement>();
        var token = json.GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token);

        var response = await client.PatchAsync($"/catalog/lessons/{draftLesson.Id}/publish", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
    [Fact]
    public async Task PublishLesson_AuthenticatedWithCsrf_AnotherOwner_Returns403()
    {
        Lesson testLesson;
        var ownerId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            testLesson = await SeedDraftLesson(ownerId, db);
        }
        using var client = factory.CreateClient();

        

        var claims = new List<Claim>()
        {
            new Claim(ClaimTypes.NameIdentifier,Guid.NewGuid().ToString()),
            new Claim("permission", "lessons.publish")
        };
        var identity = new ClaimsIdentity(claims);
        var principal = new ClaimsPrincipal(identity);
        string accessToken;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var configuration = factory.Services.GetRequiredService<IConfiguration>();
            var tokenService = scope.ServiceProvider.GetRequiredService<RefreshTokenService>();
            accessToken = tokenService.CreateAccessToken(principal, configuration);
        }
      
        using var csrfRequest = new HttpRequestMessage(HttpMethod.Get, "/auth/csrf");
        csrfRequest.Headers.Add("Cookie", $"access_token={accessToken}");
        var csrfResult = await client.SendAsync(csrfRequest);
        csrfResult.EnsureSuccessStatusCode();
        var json = await csrfResult.Content.ReadFromJsonAsync<JsonElement>();
        var token = json.GetProperty("token").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/catalog/lessons/{testLesson.Id}/publish");
        request.Headers.Add("Cookie", $"access_token={accessToken}");
        request.Headers.Add("X-CSRF-TOKEN", token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        Lesson? checkStillDraftLesson;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            checkStillDraftLesson = await db.Lessons.AsNoTracking().FirstOrDefaultAsync(l => l.Id == testLesson.Id);
        }
        Assert.NotNull(checkStillDraftLesson);
        Assert.Equal(LessonStatus.Draft, checkStillDraftLesson.Status);
    }
    [Fact]
    public async Task CorrectPublishLesson()
    {
        Lesson testLesson;
        var ownerId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            testLesson = await SeedDraftLesson(ownerId, db);
        }
        using var client = factory.CreateClient();

     

        var claims = new List<Claim>()
        {
            new Claim(ClaimTypes.NameIdentifier,ownerId.ToString()),
            new Claim("permission", "lessons.publish")
        };
        var identity = new ClaimsIdentity(claims);
        var principal = new ClaimsPrincipal(identity);
        string accessToken;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var configuration = factory.Services.GetRequiredService<IConfiguration>();
            var tokenService = scope.ServiceProvider.GetRequiredService<RefreshTokenService>();
            accessToken = tokenService.CreateAccessToken(principal, configuration);
        }
        
        using var csrfRequest = new HttpRequestMessage(HttpMethod.Get, "/auth/csrf");
        csrfRequest.Headers.Add("Cookie", $"access_token={accessToken}");
        var csrfResult = await client.SendAsync(csrfRequest);
        csrfResult.EnsureSuccessStatusCode();
        var json = await csrfResult.Content.ReadFromJsonAsync<JsonElement>();
        var token = json.GetProperty("token").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/catalog/lessons/{testLesson.Id}/publish");
        request.Headers.Add("Cookie", $"access_token={accessToken}");
        request.Headers.Add("X-CSRF-TOKEN", token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Lesson? checkPublishedLesson;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            checkPublishedLesson = await db.Lessons.AsNoTracking().FirstOrDefaultAsync(l => l.Id == testLesson.Id);
        }
        Assert.NotNull(checkPublishedLesson);
        Assert.Equal(LessonStatus.Published, checkPublishedLesson.Status);
    }
}
