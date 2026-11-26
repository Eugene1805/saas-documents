using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Saas.Documents.Infrastructure.Persistence;

public sealed class DocumentsDbContextFactory : IDesignTimeDbContextFactory<DocumentsDbContext>
{
    public DocumentsDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("DESIGNTIME_DOCUMENTS_DB_CS")
            ?? "Host=127.0.0.1;Port=5445;Database=vital_documents_design;Username=design_only;Password=design_only_placeholder";

        var builder = new DbContextOptionsBuilder<DocumentsDbContext>();
        builder.UseNpgsql(cs, npgsql =>
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "documents"));

        return new DocumentsDbContext(builder.Options);
    }
}
