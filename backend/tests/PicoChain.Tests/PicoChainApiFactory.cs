using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PicoChain.Infrastructure.Persistence;

namespace PicoChain.Tests;

public sealed class PicoChainApiFactory : WebApplicationFactory<Program>
{
    private readonly string databaseName = $"PicoChainApiTests-{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<PicoChainDbContext>>();
            services.RemoveAll<DbContextOptions<PicoChainDbContext>>();
            services.AddDbContext<PicoChainDbContext>(options =>
                options.UseInMemoryDatabase(databaseName));
        });
    }
}
