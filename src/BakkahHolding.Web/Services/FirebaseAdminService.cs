using System.Text.Json;
using FirebaseAdmin;
using FirebaseAdmin.Auth;
using Google.Apis.Auth.OAuth2;

namespace BakkahHolding.Web.Services;

/// <summary>
/// Lazily initialises the Firebase Admin SDK the first time social login actually needs it.
///
/// Previously <c>FirebaseApp.Create(...)</c> ran unconditionally in Program.cs, so a missing,
/// blank or malformed <c>Firebase:Admin</c> section (or a bad private key) threw during start-up
/// and took the whole site down with a 500.30 - even though Firebase is only used by the
/// social-login API endpoint. Now a bad Firebase configuration only disables social login and
/// is reported in the log; every other page keeps working.
/// </summary>
public sealed class FirebaseAdminService
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);

    private readonly IConfiguration _configuration;
    private readonly ILogger<FirebaseAdminService> _logger;
    private readonly object _lock = new();

    private FirebaseApp? _app;
    private DateTimeOffset _lastFailedAttemptUtc = DateTimeOffset.MinValue;

    public FirebaseAdminService(IConfiguration configuration, ILogger<FirebaseAdminService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>True when the required Firebase:Admin settings are present (does not validate the key).</summary>
    public bool IsConfigured
    {
        get
        {
            var section = _configuration.GetSection("Firebase:Admin");
            return !string.IsNullOrWhiteSpace(section["ProjectId"])
                && !string.IsNullOrWhiteSpace(section["PrivateKey"])
                && !string.IsNullOrWhiteSpace(section["ClientEmail"]);
        }
    }

    /// <summary>
    /// Returns the Firebase Auth client, or <c>null</c> when Firebase is not configured or
    /// could not be initialised. Never throws.
    /// </summary>
    public FirebaseAuth? GetAuth()
    {
        var app = GetOrCreateApp();
        return app == null ? null : FirebaseAuth.GetAuth(app);
    }

    private FirebaseApp? GetOrCreateApp()
    {
        if (_app != null)
        {
            return _app;
        }

        lock (_lock)
        {
            if (_app != null)
            {
                return _app;
            }

            // A previous attempt may already have created the default instance.
            if (FirebaseApp.DefaultInstance != null)
            {
                _app = FirebaseApp.DefaultInstance;
                return _app;
            }

            // Don't re-parse the credential on every request straight after a failure.
            if (DateTimeOffset.UtcNow - _lastFailedAttemptUtc < RetryInterval)
            {
                return null;
            }

            if (!IsConfigured)
            {
                _lastFailedAttemptUtc = DateTimeOffset.UtcNow;
                _logger.LogWarning(
                    "Firebase Admin is not configured (Firebase:Admin:ProjectId / ClientEmail / PrivateKey missing). Social login is disabled.");
                return null;
            }

            try
            {
                var section = _configuration.GetSection("Firebase:Admin");

                // The private key goes straight to the Google credential parser and is never logged.
                var serviceAccountJson = JsonSerializer.Serialize(new
                {
                    type = section["Type"] ?? "service_account",
                    project_id = section["ProjectId"],
                    private_key_id = section["PrivateKeyId"],
                    private_key = section["PrivateKey"],
                    client_email = section["ClientEmail"],
                    client_id = section["ClientId"],
                    auth_uri = section["AuthUri"] ?? "https://accounts.google.com/o/oauth2/auth",
                    token_uri = section["TokenUri"] ?? "https://oauth2.googleapis.com/token",
                    auth_provider_x509_cert_url = section["AuthProviderX509CertUrl"] ?? "https://www.googleapis.com/oauth2/v1/certs",
                    client_x509_cert_url = section["ClientX509CertUrl"]
                });

                _app = FirebaseApp.Create(new AppOptions
                {
                    Credential = GoogleCredential.FromJson(serviceAccountJson)
                });

                _logger.LogInformation("Firebase Admin SDK initialised for project {ProjectId}.", section["ProjectId"]);
                return _app;
            }
            catch (Exception ex)
            {
                _lastFailedAttemptUtc = DateTimeOffset.UtcNow;
                _logger.LogError(ex,
                    "Firebase Admin SDK could not be initialised. Check the Firebase:Admin section (the PrivateKey must keep its line breaks). Social login is disabled until this is fixed.");
                return null;
            }
        }
    }
}
