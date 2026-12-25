using System.Text.Json;
using Youling.Contracts.Sensing;
using Youling.Gateway.Protocol;
using Youling.Infrastructure.Windows.UiAutomation;

namespace Youling.Sense.Tests;

public sealed class B8PrivacyRegressionTests
{
    [Fact]
    public void PublicObservationContracts_DoNotContainRawSensitiveFields()
    {
        var windowProperties = typeof(WindowActivityObservation)
            .GetProperties()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var controlProperties = typeof(UiControlSummary)
            .GetProperties()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        AssertNoSensitiveNames(windowProperties);
        AssertNoSensitiveNames(controlProperties);
        Assert.DoesNotContain("Pixels", windowProperties);
        Assert.DoesNotContain("Pixels", controlProperties);
    }

    [Fact]
    public void RepositoryAppSettings_DoNotContainGatewayOrProviderSecrets()
    {
        var repositoryRoot = FindRepositoryRoot();
        var settings = Directory
            .EnumerateFiles(repositoryRoot, "appsettings*.json", SearchOption.AllDirectories)
            .Where(path => !path.Contains(
                $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase)
                && !path.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.NotEmpty(settings);

        foreach (var path in settings)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var flattened = Flatten(document.RootElement).ToArray();
            Assert.DoesNotContain(flattened, item =>
                item.Key.Contains("tokenSigningKey", StringComparison.OrdinalIgnoreCase)
                || item.Key.Contains("apiKey", StringComparison.OrdinalIgnoreCase)
                || item.Key.Contains("providerSecret", StringComparison.OrdinalIgnoreCase)
                || item.Key.Contains("deviceSecret", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void GatewayHealth_DoesNotExposeSecretsOrModelIdentifiers()
    {
        var health = new GatewayHealthResponse(
            "youling-gateway",
            "configuration-incomplete",
            GatewayProtocol.CurrentVersion,
            AuthenticationConfigured: false,
            RouteCount: 0);
        var json = JsonSerializer.Serialize(health, GatewayJson.Options);

        Assert.DoesNotContain("apiKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("modelId", json, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertNoSensitiveNames(IReadOnlySet<string> properties)
    {
        Assert.DoesNotContain("WindowTitle", properties);
        Assert.DoesNotContain("Title", properties);
        Assert.DoesNotContain("Name", properties);
        Assert.DoesNotContain("Value", properties);
        Assert.DoesNotContain("AutomationId", properties);
        Assert.DoesNotContain("Clipboard", properties);
        Assert.DoesNotContain("Keystrokes", properties);
        Assert.DoesNotContain("CommandLine", properties);
        Assert.DoesNotContain("ExecutablePath", properties);
    }

    private static IEnumerable<KeyValuePair<string, string?>> Flatten(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    foreach (var nested in Flatten(property.Value))
                    {
                        yield return nested;
                    }
                }
                else
                {
                    yield return new(
                        property.Name,
                        property.Value.ValueKind == JsonValueKind.String
                            ? property.Value.GetString()
                            : null);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var nested in Flatten(item))
                {
                    yield return nested;
                }
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Youling.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
