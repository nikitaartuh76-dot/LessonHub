using ASP_FINAL_PROJECT.Data;
using ASP_FINAL_PROJECT.Entities;
using ASP_FINAL_PROJECT.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ASP_FINAL_PROJECT.Tests.Integration;

[Collection("Integration")]
public sealed class LessonRegistrationConcurrencyTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetStateAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    [Fact]
    public async Task RegisterAsync_TwoUsersConcurrentlyForSingleSpot_AllowsOnlyOne()
    {
        // Arrange — создаём 2 пользователей и 1 опубликованный урок с Capacity = 1 в реальном PostgreSQL
        var host = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = $"host-{Guid.NewGuid():N}" };
        var user1 = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = $"u1-{Guid.NewGuid():N}" };
        var user2 = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = $"u2-{Guid.NewGuid():N}" };
        var lesson = new Lesson
        {
            Id = Guid.NewGuid(),
            CreatorId = host.Id,
            HostId = host.Id,
            Name = "PostgreSQL Concurrency",
            Description = "Testing FOR UPDATE under race condition",
            Address = "Online",
            StartDate = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(1).AddHours(2),
            CreationDate = DateTime.UtcNow,
            Capacity = 1,
            Status = LessonStatus.Published
        };

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.AddRange(host, user1, user2);
            db.Lessons.Add(lesson);
            await db.SaveChangesAsync();
        }

        // Act — два параллельных запроса в отдельных DI-скоупах (как 2 настоящих HTTP-запроса)
        async Task<Exception?> TryRegisterAsync(string userId)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<LessonRegistrationService>();
            try
            {
                await service.RegisterAsync(lesson.Id, userId, CancellationToken.None);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        var results = await Task.WhenAll(TryRegisterAsync(user1.Id), TryRegisterAsync(user2.Id));

        // Assert — ровно 1 успех, ровно 1 отказ "Lesson is full.", в БД ровно 1 запись
        Assert.Single(results, ex => ex is null);
        var failure = Assert.Single(results, ex => ex is not null);
        Assert.IsType<InvalidOperationException>(failure);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var registeredCount = await verifyDb.LessonRegistrations
            .CountAsync(r => r.LessonId == lesson.Id && r.Status == RegistrationStatus.Registered);
        Assert.Equal(1, registeredCount);
    }
}
