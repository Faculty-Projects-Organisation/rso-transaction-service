using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RSOTransactionMicroServiceAPI.Logic;
using RSOTransactionMicroServiceAPI.Models;
using Xunit;

namespace RSOTransactionMicroServiceAPI.Tests;

// Exercise the real HTTP pipeline with a deterministic fake logic dependency,
// never with a deployed PostgreSQL instance.
public class TransactionEndpointTests
{
    private static CancellationToken TestCancellation => TestContext.Current.CancellationToken;
    private static readonly DateTime ExampleTime = new(2026, 12, 22, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task GetAllReturnsExistingTransactions()
    {
        var example = new Transaction { ID = 9, SellerId = 1, BuyerId = 2, AdId = 3, DateTime = ExampleTime };
        await using var factory = new TestFactory(new FakeLogic { Transactions = [example] });
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/transactions/api/", TestCancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var transactions = await response.Content.ReadFromJsonAsync<List<Transaction>>(TestCancellation);
        Assert.Equal(example.ID, Assert.Single(transactions!).ID);
    }

    [Fact]
    public async Task GetUserReturnsBuyerAndSellerTransactions()
    {
        var fake = new FakeLogic
        {
            Transactions =
            [
                new Transaction { ID = 1, BuyerId = 42, SellerId = 1 },
                new Transaction { ID = 2, SellerId = 42, BuyerId = 1 },
                new Transaction { ID = 3, SellerId = 1, BuyerId = 2 }
            ]
        };
        await using var factory = new TestFactory(fake);
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/transactions/api/user/42", TestCancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var transactions = await response.Content.ReadFromJsonAsync<List<Transaction>>(TestCancellation);
        Assert.Equal(new[] { 1, 2 }, transactions!.Select(t => t.ID).ToArray());
        Assert.Equal(42, fake.LastRequestedUser);
    }

    [Fact]
    public async Task PostReturnsCreatedAndPreservesPayload()
    {
        await using var factory = new TestFactory(new FakeLogic());
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/transactions/api/", new Transaction { SellerId = 1, BuyerId = 2, AdId = 3, PriceActual = 10 }, TestCancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        var created = await response.Content.ReadFromJsonAsync<Transaction>(TestCancellation);
        Assert.NotNull(created);
        Assert.Equal(99, created.ID);
        Assert.Equal(3, created.AdId);
        Assert.Equal(10, created.PriceActual);
    }

    [Fact]
    public async Task PostReturnsBadRequestForExistingFailureContract()
    {
        await using var factory = new TestFactory(new FakeLogic { FailCreate = true });
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/transactions/api/", new Transaction { SellerId = 1, BuyerId = 2, AdId = 3 }, TestCancellation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Couldn't create the transaction.", await response.Content.ReadAsStringAsync(TestCancellation));
    }

    [Fact]
    public async Task InvalidUserIdReturnsBadRequest()
    {
        var fake = new FakeLogic();
        await using var factory = new TestFactory(fake);
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/transactions/api/user/not-an-id", TestCancellation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(fake.LastRequestedUser);
    }

    [Fact]
    public async Task OpenApiRoutesAndUiRemainAvailable()
    {
        await using var factory = new TestFactory(new FakeLogic());
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/swagger/v1/swagger.json", TestCancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestCancellation));
        var paths = json.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/transactions/api", out var collection) || paths.TryGetProperty("/transactions/api/", out collection));
        Assert.True(collection.TryGetProperty("get", out _));
        Assert.True(collection.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/transactions/api/user/{id}", out _));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi", TestCancellation)).StatusCode);
    }

    [Fact]
    public async Task YamlOpenApiParsingWorksWithPatchedTransitiveDependency()
    {
        const string yaml = "openapi: 3.0.0\ninfo:\n  title: Transaction API\n  version: v1\npaths: {}\n";
        var document = await NSwag.OpenApiYamlDocument.FromYamlAsync(yaml, cancellationToken: TestCancellation);
        Assert.Equal("Transaction API", document.Info.Title);
        Assert.Equal("v1", document.Info.Version);
    }

    private sealed class TestFactory(FakeLogic fake) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Test");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TransactionServicesRSOdB"] = "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused",
                ["Serilog:WriteTo:1:Args:path"] = Path.Combine(Path.GetTempPath(), "rso-txn-test-logs", "log-.txt")
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITransactionLogic>();
                services.AddSingleton<ITransactionLogic>(fake);
            });
        }
    }

    private sealed class FakeLogic : ITransactionLogic
    {
        public List<Transaction> Transactions { get; init; } = [];
        public bool FailCreate { get; init; }
        public int? LastRequestedUser { get; private set; }
        public Task<List<Transaction>> GetAllTransactionsAsync() => Task.FromResult(Transactions);
        public Task<List<Transaction>> GetTransactionsByUserIdAsync(int userId)
        {
            LastRequestedUser = userId;
            return Task.FromResult(Transactions.Where(t => t.BuyerId == userId || t.SellerId == userId).ToList());
        }
        public Task<Transaction> CreateTransactionAsync(Transaction newTransaction)
        {
            if (FailCreate) return Task.FromResult<Transaction>(null!);
            newTransaction.ID = 99;
            newTransaction.DateTime = ExampleTime;
            return Task.FromResult(newTransaction);
        }
    }
}
