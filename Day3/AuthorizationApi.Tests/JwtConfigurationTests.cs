using AuthorizationApi;
using Microsoft.Extensions.Configuration;

namespace AuthorizationApi.Tests;

public sealed class JwtConfigurationTests
{
    [Theory]
    [InlineData("Jwt:Key", "JWT key is missing.")]
    [InlineData("Jwt:Issuer", "JWT issuer is missing.")]
    [InlineData("Jwt:Audience", "JWT audience is missing.")]
    public void ReadRequired_WhenSettingIsMissing_ThrowsClearMessage(
        string missingSetting,
        string expectedMessage)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "test-only-signing-key-with-at-least-256-bits",
            ["Jwt:Issuer"] = "AuthorizationApi.Tests",
            ["Jwt:Audience"] = "AuthorizationApi.Tests"
        };
        settings.Remove(missingSetting);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => JwtConfiguration.ReadRequired(configuration));

        Assert.Equal(expectedMessage, exception.Message);
    }

    [Fact]
    public void ReadRequired_WithAllSettings_ReturnsConfiguredValues()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "test-only-signing-key-with-at-least-256-bits",
                    ["Jwt:Issuer"] = "AuthorizationApi.Tests",
                    ["Jwt:Audience"] = "AuthorizationApi.Tests"
                })
            .Build();

        var settings = JwtConfiguration.ReadRequired(configuration);

        Assert.Equal("test-only-signing-key-with-at-least-256-bits", settings.Key);
        Assert.Equal("AuthorizationApi.Tests", settings.Issuer);
        Assert.Equal("AuthorizationApi.Tests", settings.Audience);
    }
}
