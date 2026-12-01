using System.Security.Claims;
using ASP_FINAL_PROJECT.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;

namespace ASP_FINAL_PROJECT.Tests.Unit;

public sealed class AuthAndValidationTests
{
    [Fact]
    public void CreateAccessToken_ValidClaims_ReturnsJwtWithFilteredClaimsAnd15MinExpiry()
    {
        // Arrange
        var service = new RefreshTokenService(dbC: null!);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = Convert.ToBase64String(new byte[32]),
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience"
            })
            .Build();

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "user-42"),
            new Claim(ClaimTypes.Email, "user@example.com"),
            new Claim(ClaimTypes.Role, "Organizer"),
            new Claim("permission", "lessons.publish"),
            new Claim("internal_secret", "must-not-leak")
        ]));

        // Act
        var rawJwt = service.CreateAccessToken(principal, config);

        // Assert
        var token = new JsonWebTokenHandler().ReadJsonWebToken(rawJwt);
        Assert.Equal("test-issuer", token.Issuer);
        Assert.Contains("test-audience", token.Audiences);
        Assert.Equal("user-42", token.GetClaim(ClaimTypes.NameIdentifier).Value);
        Assert.Equal("Organizer", token.GetClaim(ClaimTypes.Role).Value);
        Assert.Equal("lessons.publish", token.GetClaim("permission").Value);
        Assert.False(token.TryGetClaim("internal_secret", out _));
        Assert.InRange(token.ValidTo - DateTime.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(16));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RegisterAsync_EmptyUserId_ThrowsArgumentException(string badUserId)
    {
        // Arrange
        var service = new LessonRegistrationService(
            dbContext: null!,
            NullLogger<LessonRegistrationService>.Instance);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.RegisterAsync(Guid.NewGuid(), badUserId, CancellationToken.None));
    }
}
