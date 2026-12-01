using Hirondelle.Managers;
using Microsoft.Extensions.DependencyInjection;

namespace Hirondelle;

public static class MigratorExtensions
{
    #region Methods

    public static IServiceCollection AddHirondelle(this IServiceCollection services) =>
        services.AddSingleton<IMigrator, MigrationManager>();

    #endregion
}