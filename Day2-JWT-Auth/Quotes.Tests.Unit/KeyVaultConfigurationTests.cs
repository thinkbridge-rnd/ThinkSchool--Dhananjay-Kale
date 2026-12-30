using Azure;
using Azure.Security.KeyVault.Secrets;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Configuration;
using QuotesApi.Data;
using QuotesApi.Infrastructure;

namespace Quotes.Tests.Unit;

/// <summary>Uses the real Key Vault provider with an in-memory client; nothing contacts Azure.</summary>
public class KeyVaultConfigurationTests
{
    private const string TestVaultUri = "https://unit-tests.vault.invalid/";

    [Theory]
    [InlineData("Development", TestVaultUri)]
    [InlineData("Staging", TestVaultUri)]
    [InlineData("Development", "not a uri")]
    [InlineData("Production", null)]
    [InlineData("Production", "")]
    [InlineData("Production", "   ")]
    public void AddKeyVaultConfiguration_NotProductionOrNoUri_NeverCreatesClient(string environment, string? vaultUri)
    {
        var builder = CreateEmptyBuilder(environment, vaultUri);

        var act = () => builder.AddKeyVaultConfiguration(
            _ => throw new InvalidOperationException("A client was created."));

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("not a uri")]
    [InlineData("unit-tests.vault.invalid")]
    [InlineData("http://unit-tests.vault.invalid/")]
    public void AddKeyVaultConfiguration_MalformedUriInProduction_FailsWithClearError(string vaultUri)
    {
        var builder = CreateEmptyBuilder("Production", vaultUri);

        var act = () => builder.AddKeyVaultConfiguration(_ => new FakeSecretClient([]));

        act.Should().Throw<InvalidOperationException>().WithMessage("KeyVault:VaultUri must be an absolute HTTPS URI*");
    }

    [Fact]
    public void AddKeyVaultConfiguration_SecretNameWithDoubleDash_MapsToSectionKey()
    {
        var builder = CreateEmptyBuilder("Production", TestVaultUri);
        Uri? requestedUri = null;

        builder.AddKeyVaultConfiguration(uri =>
        {
            requestedUri = uri;
            return new FakeSecretClient(new() { ["Jwt--Key"] = "vault-key" });
        });

        requestedUri.Should().Be(new Uri(TestVaultUri));
        builder.Configuration["Jwt:Key"].Should().Be("vault-key");
    }

    [Fact]
    public void AddKeyVaultConfiguration_VaultCannotBeRead_FailsWithClearError()
    {
        var builder = CreateEmptyBuilder("Production", TestVaultUri);
        var failure = new RequestFailedException(403, "Forbidden");

        var act = () => builder.AddKeyVaultConfiguration(_ => new FakeSecretClient([], failure));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Configuration could not be loaded from the Key Vault in KeyVault:VaultUri*")
            .Which.InnerException.Should().BeSameAs(failure);
    }

    [Fact]
    public void AddInfrastructure_AfterKeyVault_UsesConnectionStringFromVault()
    {
        var builder = CreateEmptyBuilder("Production", TestVaultUri);
        builder.Configuration["DatabaseProvider"] = "SqlServer";
        builder.AddKeyVaultConfiguration(_ => new FakeSecretClient(new()
        {
            ["ConnectionStrings--Quotes"] = "Server=from-vault.invalid;Database=Quotes"
        }));

        builder.AddInfrastructure();

        using var services = builder.Services.BuildServiceProvider();
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Database.GetDbConnection().DataSource.Should().Be("from-vault.invalid");
    }

    [Theory]
    [InlineData("Production", "Vault")]
    [InlineData("Development", "UserSecrets")]
    public async Task Configuration_EachSource_OverridesAllEarlierSources(string environment, string secretLayer)
    {
        // Lowest priority first. Each layer sets its own key and the keys of all later
        // layers, so a key has the expected value only if its layer beats all earlier ones.
        string[] layers = ["Base", "Environment", secretLayer, "EnvironmentVariables", "CommandLine"];
        var section = $"Precedence{environment}";
        string[] KeysOf(string layer) => layers[Array.IndexOf(layers, layer)..];
        string Json(string layer) =>
            $"{{\"{section}\":{{{string.Join(",", KeysOf(layer).Select(key => $"\"{key}\":\"{layer}\""))}}}}}";

        var directory = Directory.CreateTempSubdirectory("quotes-precedence-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "appsettings.json"), Json("Base"));
            await File.WriteAllTextAsync(
                Path.Combine(directory.FullName, $"appsettings.{environment}.json"), Json("Environment"));
            foreach (var key in KeysOf("EnvironmentVariables"))
            {
                Environment.SetEnvironmentVariable($"{section}__{key}", "EnvironmentVariables");
            }

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(KeyVaultConfigurationExtensions).Assembly.GetName().Name,
                ContentRootPath = directory.FullName,
                EnvironmentName = environment,
                Args =
                [
                    "--hostBuilder:reloadConfigOnChange=false",
                    $"--KeyVault:VaultUri={TestVaultUri}",
                    $"--{section}:CommandLine=CommandLine"
                ]
            });

            if (secretLayer == "UserSecrets")
            {
                // Same position, but a temporary file instead of the developer's own secrets.
                await File.WriteAllTextAsync(Path.Combine(directory.FullName, "test-secrets.json"), Json(secretLayer));
                var sources = ((IConfigurationBuilder)builder.Configuration).Sources;
                var original = sources.OfType<JsonConfigurationSource>().Single(source => source.Path == "secrets.json");
                sources[sources.IndexOf(original)] = new JsonConfigurationSource
                {
                    FileProvider = builder.Environment.ContentRootFileProvider,
                    Path = "test-secrets.json"
                };
            }

            builder.AddKeyVaultConfiguration(_ => new FakeSecretClient(
                KeysOf(secretLayer).ToDictionary(key => $"{section}--{key}", _ => "Vault")));

            await using var app = builder.Build();
            foreach (var layer in layers)
            {
                app.Configuration[$"{section}:{layer}"].Should().Be(layer);
            }
        }
        finally
        {
            foreach (var key in KeysOf("EnvironmentVariables"))
            {
                Environment.SetEnvironmentVariable($"{section}__{key}", null);
            }

            directory.Delete(recursive: true);
        }
    }

    private static WebApplicationBuilder CreateEmptyBuilder(string environment, string? vaultUri)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["KeyVault:VaultUri"] = vaultUri });
        return builder;
    }

    private sealed class FakeSecretClient(Dictionary<string, string> secrets, Exception? failure = null) : SecretClient
    {
        public override Pageable<SecretProperties> GetPropertiesOfSecrets(CancellationToken cancellationToken = default) =>
            failure is null
                ? Pageable<SecretProperties>.FromPages(
                    [Page<SecretProperties>.FromValues([.. secrets.Keys.Select(Properties)], null, null!)])
                : throw failure;

        public override Task<Response<KeyVaultSecret>> GetSecretAsync(
            string name,
            string? version,
            SecretContentType? outContentType,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Response.FromValue(
                SecretModelFactory.KeyVaultSecret(Properties(name), secrets[name]), null!));

        private static SecretProperties Properties(string name)
        {
            var properties = SecretModelFactory.SecretProperties(new Uri($"{TestVaultUri}secrets/{name}"), name: name);
            properties.Enabled = true; // the provider skips disabled secrets
            return properties;
        }
    }
}
