using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Academy.Infrastructure.Persistence;

public sealed class DirectoryDesignFactory : IDesignTimeDbContextFactory<DirectoryDb>
{
    internal static string Connection => Environment.GetEnvironmentVariable("ConnectionStrings__Academy")
        ?? "Host=localhost;Port=5433;Database=academy;Username=academy";

    public DirectoryDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<DirectoryDb>().UseNpgsql(Connection).Options);
}

public sealed class BusinessDesignFactory : IDesignTimeDbContextFactory<BusinessDb>
{
    public BusinessDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BusinessDb>().UseNpgsql(DirectoryDesignFactory.Connection).Options, Guid.Empty);
}
