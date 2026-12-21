using System.Text.Json;
using Xunit;

namespace Erp.UnitTests.Deployment;

/// <summary>
/// The container setup cannot be executed in this environment (no Docker daemon), so these tests at
/// least pin the wiring that a full-stack run depends on, including the overrides that keep the
/// Development profile from quietly falling back to the in-memory provider.
/// </summary>
public class DeploymentConfigTests
{
    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && directory is not null; i++)
        {
            if (File.Exists(Path.Combine(directory.FullName, "docker-compose.yml"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("docker-compose.yml was not found above the test output directory.");
    }

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepoRoot(), relativePath));

    [Fact]
    public void Compose_TellsTheApiToUseTheRealServices()
    {
        var compose = Read("docker-compose.yml");

        Assert.Contains("Database__Provider: \"SqlServer\"", compose);
        Assert.Contains("Redis__Enabled: \"true\"", compose);
        Assert.Contains("RabbitMq__Enabled: \"true\"", compose);
        Assert.Contains("mcr.microsoft.com/mssql/server:2022-latest", compose);
        Assert.Contains("redis:7-alpine", compose);
        Assert.Contains("rabbitmq:3-management-alpine", compose);
    }

    [Fact]
    public void Compose_StartsTheApiOnlyAfterTheServicesAreHealthy()
    {
        var compose = Read("docker-compose.yml");

        Assert.Contains("condition: service_healthy", compose);
        Assert.Contains("healthcheck:", compose);
        Assert.Contains("MSSQL_SA_PASSWORD", compose);
        Assert.Contains("ConnectionStrings__Default", compose);
        Assert.Contains("Server=sqlserver,1433", compose);
    }

    [Fact]
    public void Dockerfile_PublishesTheApiAndRunsIt()
    {
        var dockerfile = Read("Dockerfile");

        Assert.Contains("mcr.microsoft.com/dotnet/sdk:9.0", dockerfile);
        Assert.Contains("mcr.microsoft.com/dotnet/aspnet:9.0", dockerfile);
        Assert.Contains("dotnet publish src/Erp.Api/Erp.Api.csproj", dockerfile);
        Assert.Contains("ENTRYPOINT [\"dotnet\", \"Erp.Api.dll\"]", dockerfile);
        Assert.Contains("EXPOSE 8080", dockerfile);
    }

    [Fact]
    public void ComposeDoesNotRunTheApiInDevelopmentWithoutOverridingTheProvider()
    {
        var compose = Read("docker-compose.yml");
        var developmentProfile = Read("src/Erp.Api/appsettings.Development.json");

        // The Development profile points at the in-memory provider; if compose ever runs it without the
        // three overrides above, the stack comes up healthy and then ignores SQL Server entirely.
        Assert.Contains("\"Provider\": \"InMemory\"", developmentProfile);
        Assert.Contains("Database__Provider", compose);
    }

    [Fact]
    public void TheShippedConfigurationNeedsNoRedisAndNoRabbitMq()
    {
        // Finding 07: the app must start on SQL Server alone. The shipped configuration must not turn on a
        // broker, and must not carry a default administrator password.
        using var document = JsonDocument.Parse(Read("src/Erp.Api/appsettings.json"));
        var root = document.RootElement;

        Assert.False(root.GetProperty("Redis").GetProperty("Enabled").GetBoolean());
        Assert.Equal(string.Empty, root.GetProperty("Redis").GetProperty("ConnectionString").GetString());

        Assert.False(root.GetProperty("RabbitMq").GetProperty("Enabled").GetBoolean());
        Assert.Equal(string.Empty, root.GetProperty("RabbitMq").GetProperty("HostName").GetString());

        Assert.Equal("SqlServer", root.GetProperty("Database").GetProperty("Provider").GetString());

        Assert.Equal("Africa/Cairo", root.GetProperty("Reports").GetProperty("TimeZoneId").GetString());

        Assert.Equal(string.Empty, root.GetProperty("Seed").GetProperty("AdminPassword").GetString());
    }
}
