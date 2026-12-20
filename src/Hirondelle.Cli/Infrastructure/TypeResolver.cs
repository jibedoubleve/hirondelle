using Spectre.Console.Cli;

namespace Hirondelle.Cli.Infrastructure;

public sealed class TypeResolver(IServiceProvider provider) : ITypeResolver, IDisposable
{
    #region Methods

    public void Dispose() => (provider as IDisposable)?.Dispose();
    public object? Resolve(Type? type) => type is null ? null : provider.GetService(type);

    #endregion
}