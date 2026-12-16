using System.Security.Cryptography;
using System.Text;
using ASP_FINAL_PROJECT.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ASP_FINAL_PROJECT.Tests.Integration;

[Collection("Integration")]
public sealed class RefreshTokenTest(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetStateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RefreshToken_Reuse_test()
    {
        var userId = Guid.NewGuid().ToString();
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = $"user-{Guid.NewGuid():N}",
            Email = $"user-{Guid.NewGuid():N}@test.local"
        };

        string tokenA1;
        var sessionIdA = Guid.NewGuid();
        var sessionIdB = Guid.NewGuid();

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.AddAsync(user);
            await db.SaveChangesAsync();

            var service = seedScope.ServiceProvider.GetRequiredService<RefreshTokenService>();
            tokenA1 = await service.CreateRefreshTokenAsync(user.Id, sessionIdA, CancellationToken.None);
            _ = await service.CreateRefreshTokenAsync(user.Id, sessionIdB, CancellationToken.None);
            var rotated = await service.RefreshTokenAsync(tokenA1, CancellationToken.None);
            Assert.NotNull(rotated);
        }

        await using (var actScope = factory.Services.CreateAsyncScope())
        {
            var service = actScope.ServiceProvider.GetRequiredService<RefreshTokenService>();
            var reused = await service.RefreshTokenAsync(tokenA1, CancellationToken.None);
            Assert.Null(reused);
        }

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sessionATokens = await db.RefreshTokens.AsNoTracking()
                .Where(t => t.SessionId == sessionIdA)
                .ToListAsync();
            Assert.Equal(2, sessionATokens.Count);
            Assert.All(sessionATokens, t => Assert.NotNull(t.RevokedAt));

            var sessionBTokens = await db.RefreshTokens.AsNoTracking()
                .Where(t => t.SessionId == sessionIdB)
                .ToListAsync();
            var sessionBToken = Assert.Single(sessionBTokens);
            Assert.Null(sessionBToken.RevokedAt);
        }
    }

    [Fact]
    public async Task RefreshTokenExpiredTest()
    {
        var userId = Guid.NewGuid().ToString();
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.AddAsync(new ApplicationUser
            {
                Id = userId,
                UserName = $"user-{Guid.NewGuid():N}"
            });
            await db.RefreshTokens.AddAsync(new RefreshToken
            {
                TokenHash = tokenHash,
                UserId = userId,
                SessionId = Guid.NewGuid(),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-4)
            });
            await db.SaveChangesAsync();
        }

        await using (var actScope = factory.Services.CreateAsyncScope())
        {
            var service = actScope.ServiceProvider.GetRequiredService<RefreshTokenService>();
            var expToken = await service.RefreshTokenAsync(rawToken, CancellationToken.None);
            Assert.Null(expToken);
        }

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var token = await db.RefreshTokens.AsNoTracking()
                .FirstOrDefaultAsync(t => t.TokenHash == tokenHash);
            Assert.NotNull(token);
            Assert.Null(token.RevokedAt);
        }
    }
}
