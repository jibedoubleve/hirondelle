using Hirondelle.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace Hirondelle;

public static class MigratorExtensions
{
    #region Methods

    /// <summary>
    /// Registers <see cref="IMigrator"/> as a singleton so it can be injected to run the migrations.
    /// </summary>
    public static IServiceCollection AddHirondelle(this IServiceCollection services) =>
        services.AddSingleton<IMigrator, SqliteMigrator>();

    #endregion
}