using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration.EnvironmentVariables;

namespace QuotesApi.Configuration;

public static class KeyVaultConfigurationExtensions
{
    public const string VaultUriKey = "KeyVault:VaultUri";

    /// <summary>
    /// Adds Azure Key Vault in Production when KeyVault:VaultUri is set. Secrets override the
    /// JSON files; environment variables and command-line arguments override secrets.
    /// A secret named "Jwt--Key" supplies "Jwt:Key". Secrets are read once, at startup.
    /// </summary>
    /// <param name="createClient">Replaces the Azure client in tests.</param>
    public static WebApplicationBuilder AddKeyVaultConfiguration(
        this WebApplicationBuilder builder,
        Func<Uri, SecretClient>? createClient = null)
    {
        if (!builder.Environment.IsProduction())
        {
            return builder;
        }

        var configuredUri = builder.Configuration[VaultUriKey];
        if (string.IsNullOrWhiteSpace(configuredUri))
        {
            return builder;
        }

        if (!Uri.TryCreate(configuredUri.Trim(), UriKind.Absolute, out var vaultUri)
            || vaultUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"{VaultUriKey} must be an absolute HTTPS URI such as https://<vault-name>.vault.azure.net/. " +
                "Leave it blank to run without Key Vault.");
        }

        // DefaultAzureCredential uses the managed identity when running in Azure.
        var client = createClient?.Invoke(vaultUri)
            ?? new SecretClient(vaultUri, new DefaultAzureCredential());

        var keyVaultSource = new ConfigurationBuilder()
            .AddAzureKeyVault(client, new AzureKeyVaultConfigurationOptions())
            .Sources.Single();

        try
        {
            // Later sources win. Inserting a source also loads it.
            var sources = ((IConfigurationBuilder)builder.Configuration).Sources;
            sources.Insert(FindEnvironmentVariablesIndex(sources), keyVaultSource);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Configuration could not be loaded from the Key Vault in {VaultUriKey}. Check that the vault " +
                "is reachable and that the application's identity may list and read its secrets.",
                exception);
        }

        return builder;
    }

    // The host's own ASPNETCORE_ and DOTNET_ sources have a prefix and come before the JSON files.
    private static int FindEnvironmentVariablesIndex(IList<IConfigurationSource> sources)
    {
        for (var index = sources.Count - 1; index >= 0; index--)
        {
            if (sources[index] is EnvironmentVariablesConfigurationSource source
                && string.IsNullOrEmpty(source.Prefix))
            {
                return index;
            }
        }

        return sources.Count;
    }
}
