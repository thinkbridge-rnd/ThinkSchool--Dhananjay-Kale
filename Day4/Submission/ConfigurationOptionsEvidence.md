# Day 4 — Configuration and IOptions

## 1. Strongly Typed JWT Options

File: ConfigurationApi/Options/JwtOptions.cs

The JwtOptions record defines Audience, AccessTokenLifetime, and SigningKey.
The signing key is supplied through User Secrets locally, not appsettings.json.

## 2. appsettings.json

    "Jwt": {
      "Audience": "ThinkSchoolApi",
      "AccessTokenLifetime": "00:15:00"
    }

## 3. Dependency Injection

    builder.Services.Configure<JwtOptions>(
        builder.Configuration.GetSection("Jwt"));

## 4. Service Injection

TokenService uses IOptions<JwtOptions> through constructor injection.

JwtRequestSettingsService demonstrates IOptionsSnapshot<JwtOptions>.

JwtMonitorService demonstrates IOptionsMonitor<JwtOptions>.

## 5. Configuration Precedence Verification

| Source | Audience | Lifetime |
|---|---|---|
| appsettings.json | ThinkSchoolApi | 00:15:00 |
| appsettings.Development.json | ThinkSchoolDevelopmentApi | 00:30:00 |
| Environment variable | ThinkSchoolEnvironmentApi | 00:30:00 |

All three options endpoints returned the expected values.

## 6. User Secrets

Initialized User Secrets and stored Jwt:SigningKey outside the repository.
The API returns only SigningKeyConfigured and never exposes the secret.

## 7. What I Learned

Strongly typed options make configuration easier to maintain and inject through dependency injection. I learned the differences between IOptions, IOptionsSnapshot, and IOptionsMonitor, and verified configuration precedence.

## 8. What Could Break

Incorrect configuration section names or property names can cause options to receive default values. Committing secrets exposes credentials. Incorrect service lifetimes can cause dependency injection errors or stale configuration.

## 9. IOptionsMonitor Change Notifications

`JwtMonitorService` uses `IOptionsMonitor<JwtOptions>`.

- `CurrentValue` reads the latest options value.
- `OnChange` registers a callback when configuration changes.
- The service returns only a safe configuration summary and never exposes the signing key.

## 10. Verification Results

- Full solution build: succeeded.
- Full solution tests: 169 passed, 0 failed, 0 skipped.
- Configuration endpoints: all three returned expected values.
- Configuration precedence: environment variable overrides Development JSON, which overrides appsettings JSON.
- User Secrets: signing key stored outside the repository.
