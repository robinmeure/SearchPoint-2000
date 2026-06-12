using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;

namespace SitePages.Ingestion;

/// <summary>
/// Builds the Microsoft Graph application credential from configuration, supporting either
/// a client secret or an X.509 certificate (PFX file, PEM file, or Windows certificate store).
/// </summary>
public static class GraphAuth
{
    public static TokenCredential CreateCredential(IConfiguration config)
    {
        var tenantId = config["Graph:TenantId"]
            ?? throw new InvalidOperationException("Graph:TenantId is required.");
        var clientId = config["Graph:ClientId"]
            ?? throw new InvalidOperationException("Graph:ClientId is required.");

        var certificate = LoadCertificate(config);
        if (certificate is not null)
        {
            var options = new ClientCertificateCredentialOptions
            {
                // Send the full chain (x5c) so subject-name/issuer (SNI) auth works.
                SendCertificateChain = true
            };
            return new ClientCertificateCredential(tenantId, clientId, certificate, options);
        }

        var clientSecret = config["Graph:ClientSecret"];
        if (!string.IsNullOrWhiteSpace(clientSecret))
            return new ClientSecretCredential(tenantId, clientId, clientSecret);

        throw new InvalidOperationException(
            "No Graph credential configured. Provide Graph:ClientSecret or Graph:Certificate settings.");
    }

    /// <summary>
    /// Returns true when certificate-based auth is configured (file path or store thumbprint).
    /// </summary>
    public static bool UsesCertificate(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(config["Graph:Certificate:Path"]) ||
        !string.IsNullOrWhiteSpace(config["Graph:Certificate:Thumbprint"]);

    private static X509Certificate2? LoadCertificate(IConfiguration config)
    {
        var path = config["Graph:Certificate:Path"];
        var password = config["Graph:Certificate:Password"];
        var thumbprint = config["Graph:Certificate:Thumbprint"];

        if (!string.IsNullOrWhiteSpace(path))
            return LoadFromFile(path, password);

        if (!string.IsNullOrWhiteSpace(thumbprint))
            return LoadFromStore(config, thumbprint);

        return null;
    }

    private static X509Certificate2 LoadFromFile(string path, string? password)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Certificate file not found: {path}", path);

        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".pem" or ".crt" or ".cer" => X509Certificate2.CreateFromPemFile(path, password),
            _ => X509CertificateLoader.LoadPkcs12FromFile(
                    path, password, X509KeyStorageFlags.EphemeralKeySet)
        };
    }

    private static X509Certificate2 LoadFromStore(IConfiguration config, string thumbprint)
    {
        var storeName = Enum.TryParse<StoreName>(config["Graph:Certificate:StoreName"], out var sn)
            ? sn : StoreName.My;
        var storeLocation = Enum.TryParse<StoreLocation>(config["Graph:Certificate:StoreLocation"], out var sl)
            ? sl : StoreLocation.CurrentUser;

        using var store = new X509Store(storeName, storeLocation);
        store.Open(OpenFlags.ReadOnly);

        var normalized = thumbprint.Replace(" ", "").Replace(":", "").ToUpperInvariant();
        var found = store.Certificates.Find(X509FindType.FindByThumbprint, normalized, validOnly: false);

        if (found.Count == 0)
            throw new InvalidOperationException(
                $"Certificate with thumbprint '{normalized}' not found in {storeLocation}/{storeName}.");

        return found[0];
    }
}
