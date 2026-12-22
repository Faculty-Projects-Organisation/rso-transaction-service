using System.Linq.Expressions;
using RSOTransactionMicroServiceAPI.Logic;
using RSOTransactionMicroServiceAPI.Models;
using RSOTransactionMicroServiceAPI.Repository;
using Xunit;

namespace RSOTransactionMicroServiceAPI.Tests;

public class TransactionLogicTests
{
    [Fact]
    public async Task EmptyRepositoryAssignsFirstIdAndSaves()
    {
        using var unit = new InMemoryUnitOfWork([]);
        var before = DateTime.UtcNow;
        var result = await new TransactionLogic(unit).CreateTransactionAsync(new Transaction { BuyerId = 2, SellerId = 1, AdId = 3 });
        Assert.Equal(1, result.ID);
        Assert.InRange(result.DateTime, before, DateTime.UtcNow);
        Assert.Equal(DateTimeKind.Utc, result.DateTime.Kind);
        Assert.Equal(1, unit.SaveCount);
        Assert.Single(unit.Repository.Transactions);
    }

    [Fact]
    public async Task CreateAssignsIdAfterExistingMaximum()
    {
        using var unit = new InMemoryUnitOfWork([new Transaction { ID = 9 }, new Transaction { ID = 3 }]);
        var result = await new TransactionLogic(unit).CreateTransactionAsync(new Transaction());
        Assert.Equal(10, result.ID);
        Assert.Equal(3, unit.Repository.Transactions.Count);
        Assert.Equal(1, unit.SaveCount);
    }

    [Fact]
    public async Task UserFilterIncludesBuyingAndSelling()
    {
        using var unit = new InMemoryUnitOfWork(
            [new Transaction { ID = 1, BuyerId = 42 }, new Transaction { ID = 2, SellerId = 42 }, new Transaction { ID = 3, BuyerId = 19, SellerId = 7 }]);
        var result = await new TransactionLogic(unit).GetTransactionsByUserIdAsync(42);
        Assert.Equal(new[] { 1, 2 }, result.Select(t => t.ID).ToArray());
    }

    [Fact]
    public async Task RepositoryFailurePreservesNullFailureContract()
    {
        using var unit = new InMemoryUnitOfWork([]);
        unit.Repository.ThrowOnRead = true;
        var logic = new TransactionLogic(unit);
        Assert.Null(await logic.GetAllTransactionsAsync());
        Assert.Null(await logic.CreateTransactionAsync(new Transaction()));
        Assert.Equal(0, unit.SaveCount);
    }

    private sealed class InMemoryUnitOfWork(List<Transaction> transactions) : IUnitOfWork
    {
        public MemoryRepository Repository { get; } = new(transactions);
        public ITransactionRepository TransactionRepository => Repository;
        public int SaveCount { get; private set; }
        public Task<int> SaveChangesAsync()
        {
            SaveCount++;
            return Task.FromResult(1);
        }
        public void Dispose() { }
    }

    private sealed class MemoryRepository(List<Transaction> transactions) : ITransactionRepository
    {
        public List<Transaction> Transactions { get; } = transactions;
        public bool ThrowOnRead { get; set; }
        public Task<List<Transaction>> GetAllAsync() => ThrowOnRead
            ? Task.FromException<List<Transaction>>(new InvalidOperationException("Test database fault"))
            : Task.FromResult(Transactions.ToList());
        public Task<List<Transaction>> GetManyAsync(Expression<Func<Transaction, bool>>? filter = null,
            Func<IQueryable<Transaction>, IOrderedQueryable<Transaction>>? orderBy = null,
            int? top = null, int? skip = null, params string[] includeProperties)
        {
            IQueryable<Transaction> query = Transactions.AsQueryable();
            if (filter is not null) query = query.Where(filter);
            if (orderBy is not null) query = orderBy(query);
            if (skip.HasValue) query = query.Skip(skip.Value);
            if (top.HasValue) query = query.Take(top.Value);
            return Task.FromResult(query.ToList());
        }
        public Task<Transaction> InsertAsync(Transaction entity)
        {
            Transactions.Add(entity);
            return Task.FromResult(entity);
        }
        public Task InsertAsync(List<Transaction> entities)
        {
            Transactions.AddRange(entities);
            return Task.CompletedTask;
        }
        public Task UpdateAsync(Transaction entity) => throw new NotSupportedException("Not used by the current transaction logic.");
    }
}
