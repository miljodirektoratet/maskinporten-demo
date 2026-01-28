using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;

LoadEnvFileIfPresent(".env");

var config = MaskinportenConfig.LoadFromEnvironment();
var rsa = LoadRsaKey(config.KeyPath, config.KeyPassword);
var assertion = BuildAssertion(config, rsa);

using var httpClient = new HttpClient();
var tokenResponse = await ExchangeToken(httpClient, config, assertion);

var outputFormat = ParseOutput(args);
var jsonOptions = new JsonSerializerOptions { WriteIndented = outputFormat == "pretty" };
Console.WriteLine(JsonSerializer.Serialize(tokenResponse, jsonOptions));

static string ParseOutput(string[] args)
{
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i].StartsWith("--output", StringComparison.OrdinalIgnoreCase))
        {
            if (args[i].Contains('='))
            {
                var value = args[i].Split('=', 2)[1];
                return value.ToLowerInvariant();
            }

            if (i + 1 < args.Length)
            {
                return args[i + 1].ToLowerInvariant();
            }
        }
    }

    return "pretty";
}

static void LoadEnvFileIfPresent(string path)
{
    var envPath = FindEnvFile(path);
    if (envPath is null)
    {
        return;
    }

    foreach (var line in File.ReadAllLines(envPath))
    {
        var trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
        {
            continue;
        }

        var separatorIndex = trimmed.IndexOf('=');
        if (separatorIndex <= 0)
        {
            continue;
        }

        var key = trimmed[..separatorIndex].Trim();
        var value = trimmed[(separatorIndex + 1)..].Trim();
        Environment.SetEnvironmentVariable(key, value);
    }
}

static string? FindEnvFile(string fileName)
{
    var searchRoots = new[]
    {
        Directory.GetCurrentDirectory(),
        AppContext.BaseDirectory,
        Path.GetDirectoryName(Environment.ProcessPath),
    };

    foreach (var root in searchRoots)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            continue;
        }

        var directory = new DirectoryInfo(root);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }
    }

    return null;
}

static RSA LoadRsaKey(string path, string? password)
{
    if (!File.Exists(path))
    {
        throw new FileNotFoundException($"Private key not found at '{path}'");
    }

    var pem = File.ReadAllText(path, Encoding.UTF8);
    var rsa = RSA.Create();

    if (!string.IsNullOrEmpty(password))
    {
        rsa.ImportFromEncryptedPem(pem, password);
    }
    else
    {
        rsa.ImportFromPem(pem);
    }

    return rsa;
}

static string BuildAssertion(MaskinportenConfig config, RSA rsa)
{
    if (string.IsNullOrWhiteSpace(config.Audience))
    {
        throw new InvalidOperationException(
            "Maskinporten audience is not configured. " +
            "Set MASKINPORTEN_AUDIENCE (e.g. https://test.maskinporten.no/).");
    }

    var securityKey = new RsaSecurityKey(rsa)
    {
        KeyId = string.IsNullOrWhiteSpace(config.KeyId) ? null : config.KeyId
    };

    var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.RsaSha256);

    var now = DateTime.UtcNow;

    object[] authDetails = [];
    
    if (config.Organization is not null)
    {
        authDetails =
        [
            new Dictionary<string, object>
            {
                ["type"] = "urn:altinn:systemuser",
                ["systemuser_org"] = new Dictionary<string, string>
                {
                    ["authority"] = "iso6523-actorid-upis",
                    ["ID"] = "0192:" + config.Organization,
                },
            }
        ];
    }
    var claims = new Dictionary<string, object>
    {
        // Required
        ["scope"] = config.Scope,

        // Recommended
        ["jti"] = Guid.NewGuid().ToString(),
    };

    if (authDetails.Length > 0)
    {
        claims["authorization_details"] = authDetails;
    }

    var descriptor = new SecurityTokenDescriptor
    {
        Issuer = config.ClientId,          // iss
        Audience = config.Audience,        // aud
        Claims = claims,
        IssuedAt = now,                    // iat
        Expires = now.AddSeconds(120),     // exp (<= 120s)
        SigningCredentials = credentials,
    };

    var handler = new JwtSecurityTokenHandler();
    var token = handler.CreateJwtSecurityToken(descriptor);
    return handler.WriteToken(token);
}

static async Task<Dictionary<string, object>> ExchangeToken(HttpClient httpClient, MaskinportenConfig config, string assertion)
{
    using var content = new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
        ["assertion"] = assertion,
        ["scope"] = config.Scope,
    });

    content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

    var response = await httpClient.PostAsync(config.TokenEndpoint, content);
    var responseBody = await response.Content.ReadAsStringAsync();

    if (!response.IsSuccessStatusCode)
    {
        throw new InvalidOperationException(
            $"Token request failed with status {(int)response.StatusCode}: {responseBody}");
    }

    var options = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true
    };

    var parsed = JsonSerializer.Deserialize<Dictionary<string, object>>(responseBody, options);
    return parsed ?? new Dictionary<string, object>();
}

internal record MaskinportenConfig(
    string ClientId,
    string Scope,
    string Audience,
    string TokenEndpoint,
    string KeyPath,
    string? KeyPassword,
    string? KeyId,
    string? Organization)
{
    public static MaskinportenConfig LoadFromEnvironment()
    {
        var required = new[]
        {
            "MASKINPORTEN_CLIENT_ID",
            "MASKINPORTEN_SCOPE",
            "PRIVATE_KEY_PATH",
        };

        var missing = required
            .Where(key => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(key)))
            .ToList();

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Missing required environment variables: {string.Join(", ", missing)}");
        }

        return new MaskinportenConfig(
            ClientId: Environment.GetEnvironmentVariable("MASKINPORTEN_CLIENT_ID")!,
            Scope: Environment.GetEnvironmentVariable("MASKINPORTEN_SCOPE")!,
            Audience: Environment.GetEnvironmentVariable("MASKINPORTEN_AUDIENCE") ?? string.Empty,
            TokenEndpoint: Environment.GetEnvironmentVariable("MASKINPORTEN_TOKEN_ENDPOINT") ?? "https://maskinporten.no/token",
            KeyPath: Environment.GetEnvironmentVariable("PRIVATE_KEY_PATH")!,
            KeyPassword: Environment.GetEnvironmentVariable("PRIVATE_KEY_PASSWORD"),
            KeyId: Environment.GetEnvironmentVariable("PRIVATE_KEY_KID"),
            Organization: Environment.GetEnvironmentVariable("MASKINPORTEN_SYSTEMUSER_ORGANIZATION")
        );
    }
}
