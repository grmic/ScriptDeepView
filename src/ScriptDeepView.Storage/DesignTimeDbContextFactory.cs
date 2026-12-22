using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ScriptDeepView.Storage;

/// <summary>Utilisée uniquement par <c>dotnet ef</c> pour générer les migrations.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ScriptDeepViewDbContext>
{
    public ScriptDeepViewDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ScriptDeepViewDbContext>().UseSqlite("Data Source=design.db").Options);
}
